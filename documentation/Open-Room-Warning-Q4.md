# Solve3D: warn when a room lacks a wall, floor or ceiling in the input

PR record. Branch `claude/open-room-warning-q4` into `sow/2026-Q4`, from `a0ed9f7` (the closeout of #119).

## Problem

When one panel of a room is missing in the input, the solve leaves the room out and the other rooms are closed. `Create.Spaces` then
returns them without any Warning. Home without panel 105 (external wall, 2.9 m2) or 71 (exposed floor, 5.0 m2) gives 17 spaces instead of
18; the only traces are 10 and 22 native naked edges in an Info line. It was so before #119 too.

**Cause.** The faces of the lost room are not published, so the published faces have no free edge and the closure gate passes.
`DrawnVolumeCheck` compares with the closed volumes of the drawing, and a room without one of its sides is no closed volume.

## Change

`OpenRoomCheck` (new, internal) runs after every solve that gives rooms and adds one Warning, `DrawnRoomOpen`, with the positions.
`Create.Spaces` and the Standard room workflow pass it on, as they do for the drawn volumes. Nothing is refused or changed: no geometry,
tolerance, golden value, baseline entry, Grasshopper port or native code.

A probe stands half-way between each side of a panel and the panel opposite. It counts when it lies in no room and in no drawn volume, and:

1. everything open lies on one side of it: at least 95 % of the directions in the opposite half of the view meet a panel;
2. 0.6 m further towards the open side there are still panels all around, so a flat roof with parapets does not count;
3. a second such probe is in sight;
4. one of the panels bounds no room on either side, or two probes meet panels in 80 % of all directions. A recess in a facade fails here,
   because its panels bound the rooms behind them.

If the check fails, the existing `DrawnVolumeCheckSkipped` Warning says so and the solve is returned.

## Results

Forced managed, band 0, one panel removed at a time.

| Model | Runs | Result |
| --- | ---: | --- |
| Home, external panels that cost a room | 61 | 53 named, 8 not: cupboards about 0.4 m deep |
| Home, external panels that cost no room | 2 | none named |
| Home, internal panels | 43 | none named: the two rooms become one closed room |
| whole-level-flat, every 37th panel from 0 and 11 | 8 | 5 rooms lost, 5 named |

The complete models stay quiet: Home (also on the default route, and turned 17 and tilted 20 degrees), Face3D-home, House-TwoStorey,
three-spaces, tilted-two-spaces, two-level-tilted, whole-level flat, tilted and Towers, and both corrected Towers (machine-local).
Revit-home (7 rooms from 39 raw panels, where the reconstructed model has 10) now names 11 open places.

## Limits

- Not found: a room that lacks more than one side, a missing partition, and a place less than about 1.2 m deep towards its
  missing side.
- A loggia with panels of its own, or a deep courtyard with a floor, can be named. The message therefore says "if it is a room".
- One lost room can be named twice when a panel divides the view inside it, and an adjoining recess can be named with it (5 of the 53).

## Tests

`OpenRoomCheckTests` (unit, 52 cases): each side missing in four positions and both face orders, wide low rooms, balcony, canopy, parapets,
second skin, garden walls, recess. `OpenRoomCheckIntegrationTests` (native, 12 cases): Home without a panel, and eight complete models.

## Validation (local, Release, OCCT 8.0.0)

SAM `74c670199b454b7b1d60ebd0c2191dcf04f092d0`, SAM_Solver `a208875bf30f36d96b7276ca2d4acf2e450ab614`, native library built from this source
(no native change here).

- Unit: 2500 passed.
- Native: 933 tests, 912 passed, 14 known failures from `native-test-baseline.json`, 7 not run (machine-local files). Nothing outside
  the baseline. Run in parallel parts; one part passed its time limit and was run again, split by class.
- Grasshopper: 71 passed.

## Files

`OpenRoomCheck.cs` (new), `DiagnosticCode.cs` (`DrawnRoomOpen`, appended at the end), `DrawnVolumeCheck.cs` (`IsCode`), `Modify/Solve.cs`,
`Create/Spaces.cs` (comment), two new test files, `RecoveryReportTests.cs` (highest code 38 to 39), `native-test-inventory.txt` (12 new ids),
`TESTING.md`, this record.
