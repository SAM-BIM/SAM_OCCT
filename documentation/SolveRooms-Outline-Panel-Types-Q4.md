# SolveRooms: panel types on tilted outline models (Q4)

## Status

Local branch `fix/outline-tilted-types-q4` from `sow/2026-Q4` `2cafef0`. Code tested at `27c3e5f`.
**Not pushed, no PR.** Owner decision (2026-12-28, relayed by the coordinating session): groundwork now, final changes
after #121 merges, one at a time, with the lost-rooms fix first and this one second.

## Fault

A building drawn as room outlines and tilted by more than 5 degrees got shared walls typed `FloorInternal` and
outside walls typed `FloorExposed` or `Roof`, with the matching constructions. `SAMAnalytical.Check` does not report it.

Cause: the outline route of `RecoverRoomSkins` builds through `BuildBoundaries`, and
`Analytical.OCCT.Create.AdjacencyCluster` reads wall, floor and roof from the **world** vertical with a 5 degree wall
limit (`maxAngle`). The types changed between 4.9 and 5.1 degrees on all three Generic models. The closed-skin route
already types about the building axis.

## Change

`Create/RecoverDeclaredPanels.cs` only. When `BuildingUp` (from the declared panel types) is not world Z,
`BuildBoundaries` repeats the same 5 degree rule about the building's vertical, applies the same ground convention, and
assigns the default construction for the new type. A roof or floor that the tilt has turned past vertical is left out of
the ground convention, which would otherwise read it as the opposite cap.

- Upright models skip the new step.
- `RecoverDeclaredPanels` shares `BuildBoundaries`, so tilted declared-surface inputs are corrected too.
- `RecoverPolygonalSkins.cs` and `RecoverRoomSkins.cs` are not changed, because #121 and other work are editing them.

## Tests

- `OutlinePanelTypeIntegrationTests`: the three Generic models (fixtures in `Fixtures/RoomSkins`), tilts 2.9, 8.6, 20,
  45, 60, 80 and 85 degrees about three axes; types, constructions and areas equal the upright ones. Pinned upright
  types, and the `SolveAligned` Auto path that the Grasshopper component uses.
- `DeclaredPanelRecoveryTests`: the tilted outline test now compares panel types (19 to 89 degrees); new tilted test
  for declared surfaces.
- Before the change: 65 of 78 selected tests failed. After it: the focused set passed 223 of 223.
- Removing the past-vertical guard fails the 85 degree pitched-roof case.

## Results of the full suites

RESULTS

## Limits and open points

- A tilted model keeps the existing elevation-based ground rule at world z = 0.
- Not run in Rhino or Grasshopper.
- #121 (`claude/solve-rooms-level-bucket-q4-2170ad`) rebuilds merged outline rooms through `FinishRooms`, which already
  types about the building axis. Its comparison of types before and after a merge should now agree on tilted outline
  models; that combination is **not tested**. Both branches add lines to `native-test-inventory.txt`.

## Next step

Wait for the coordinating session to say it is this branch's turn (after #121 and the lost-rooms fix). Then update from
`sow/2026-Q4`, rerun all suites, run a tilted outline model with `bucketBetweenLevels_` 0.21, push and open a draft PR.
