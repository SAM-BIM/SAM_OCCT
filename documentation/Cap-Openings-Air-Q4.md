# Clean3D and Extend3D: `closeGapsUpTo_` decides which floor and roof openings are closed

## Status

Draft, SAM-BIM/SAM_OCCT#113. Branch `claude/cap-openings-air-q4`, base `sow/2026-Q4`, first cut at `6db7e60`. Companion of SAM-BIM/SAM#248.
Tested code: `85a1b58`, on Q4 `e32483d` ("Extend3D without growth" below); later commits change this record only. Before it: `e92903c`, which fixes the
findings of the independent review of `fb1dcd0`.
A second independent review of `cbfc4ac` accepted the four fixes and asked for the stair results below. On 2026-12-23 Q4 `e32483d` was merged in without conflicts. It brings SAM-BIM/SAM_OCCT#114, the edge-count fix in `Create.Spaces`. The
validation tables below are for `e92903c`, before that merge, unless they say otherwise. Work started in a Codex session and was finished by Claude Code on 2026-12-22.

**Merge order: this PR first, then SAM-BIM/SAM#248.** The results are the same with and without #248, so this PR does not wait for it.
Not merged, not marked ready: the owner decides.

## Why

`Extend3D` grew each floor and roof with SAM's `Face2D.Offset`, which lost every hole. That filled real stairs and hid gaps in the source
slabs, silently. SAM#248 corrects the offset, and then three Softhouse stairs open without a boundary and one source gap joins two storeys.

## The rule

Geometry alone cannot tell a stair, shaft or atrium from a gap between two slab pieces: both are the same loop once the pieces are merged.
In Softhouse the source gap is 1.34 m wide and the stairs are 1.73 to 1.77 m. Owner decision of 2026-12-22: closing gaps with a warning is an
optional compatibility mode, and an opening without an Air panel is not taken to be missing slab.

| Part of a floor or roof opening | Result | Message |
|---|---|---|
| An Air panel on that level covers it | always stays open | `OPENING_KEPT`, Info |
| Not covered, wider than `closeGapsUpTo_` | stays open; the spaces on both sides join there | `OPENING_UNDECLARED`, **Warning** |
| Not covered, up to `closeGapsUpTo_` wide | closed: a supplied opening by the clean step, one between slab pieces before the cap grows | "Closed a gap" or `SLAB_GAP_CLOSED`, **Warning**, once |
| A whole loop narrower than 1 mm | closed, as before | `COLLAPSED_LOOP`, Info (none in Clean3D) |

An Air panel keeps its own opening apart, not the two rooms as a whole: **if any other opening between the same two rooms stays open, they
become one room and the Air panel is no longer in the final model** (see "Stairs in the final model").

Each warning gives the area, width and place. "On that level" is the solver's own level rule: within 5 degrees, and within 0.15 m or
`bucketBetweenLevels` if that is larger. No tolerance was changed; the limit is compared with the existing 1e-6 m distance tolerance.

| `closeGapsUpTo_` | Meaning | Used by |
|---|---|---|
| `0` | every opening stays open | default of a newly placed Clean3D or Extend3D |
| a width, e.g. `0.4` | only narrower parts are closed | when set |
| no limit (API: positive infinity; Grasshopper: a very large value) | every uncovered opening is closed: the compatibility mode | definitions saved without the input, all existing API calls, `Solve3D`, `SolveRooms` |

### How the width is measured

**Width = the diameter of the largest circle that fits inside the opening.**

| Shape | Width |
|---|---|
| Rectangle or straight strip | the short side, whatever the length |
| Round shaft | its diameter |
| Triangle with sides 3, 4 and 5 m | 2 m |
| 0.17 m strip with a 1 m bulge | 1 m: the widest place counts, not the average |
| L-shaped 0.17 m strip | 0.199 m: the bend counts up to 17 % more than the legs |

So an irregular opening with one wide place stays open as a whole. Where an Air panel covers part of an opening, each connected piece it leaves
uncovered is measured and decided on its own, however narrow, and the limit 0 keeps them all. An Air panel covers its real area: a hole in it
covers nothing. A remainder up to the 1e-6 m distance tolerance counts as covered. With nothing to close, the opening stays as supplied. A piece that would be closed but is surrounded by the opening
stays open too, because it would be a floating island of slab; it is reported as open. `CapOpenings.Width` has the calculation and
`Width_IrregularOpenings_IsTheDiameterOfTheLargestCircleInside` these cases.

## Changes

- `CapOpenings` (new): the rule and the width.
- `Clean3D` and `Extend3D`: one new overload each with a required `closeGapsUpTo`. The existing signatures are unchanged and close everything.
  Clean3D decides about openings drawn in a supplied floor or roof, with or without an Air panel over part of them; Extend3D also about those
  that form between slab pieces. In sequence each gap is closed and reported once.
- `SolveRooms`: shows each closed opening once as a warning. It discarded them before.
- `OpenPanels3D` no longer repeats opening lines: it runs without the Air panels and called a kept stair closed in the Extend3D component.
- `SnappedPanel.GrowOutward`: offsets the outline only; openings keep size and position. `GrowOutwardTo` and the wall-stack caller use it.
- `Clean3D`, `Extend3D`: Air panels are carried through with the same Guid, type and outline. One that lies over a floor or roof is moved
  onto it (Softhouse: 25 mm), never onto a wall. What is a wall follows the up axis of the level, so tilted models work too.
- An outline with a zero-width spike (one roof in `Face3D-home`) is repaired and not grown, with a Warning. The old offset repaired it by
  accident. Growing it covers the next roof (161 panels instead of 160, 4 native tests fail), so it is left at its supplied size.
- Grasshopper: `closeGapsUpTo_` on `Clean3D` (0.7.0 to 0.8.0) and `Extend3D` (0.11.0 to 0.12.0), always shown on a new component. No GUID
  change. Openings closed by the clean step are now also warnings on the component.

### Independent review of `fb1dcd0`

Each finding was first reproduced with failing tests: 28 of the new cases failed on `fb1dcd0`, in both input orders.

| Finding | Correction |
|---|---|
| A vertical Air panel 0.1 m from a parallel wall moved onto the wall | only floors and roofs are targets |
| An Air panel with a hole round the opening counted as covering it | its real area counts; the decision and messages equal those without the Air panel |
| Clean3D left a partly covered supplied opening undecided | it applies the limit to each uncovered part, as Extend3D does |
| A 0.5 mm remainder beside an Air panel was closed at 0 without a message | it follows the limit and is reported; at 0 the opening stays as supplied |
| Found with the tests: Clean3D took the window of a wall tilted more than 20 degrees for a floor opening | it uses the up axis of the level. This axis decides about openings only, so walls snap as before |

One earlier assertion changed, not its geometry: the strip in `CleanThenExtend_AirOverPartOfTheGap` is now closed by the clean step inside
Extend3D when the input is cleaned again, so the test asks for exactly one closure warning from any stage.

No tolerance, golden value or native baseline entry was changed. `Solve3D_ManagedPath_Face3DHome_PlaneTargetRebaseline` still fails as in
the baseline, so its entry stays.

### Extend3D without growth (`fillMargin_` 0)

Third independent review, of `90f1afa`: the component said that `closeGapsUpTo_` has no effect when `fillMargin_` is 0, and openings left open
then got no warning. Both were wrong. Extend3D applies the limit twice:

1. **Internal clean:** to openings drawn in a supplied floor or roof. Skipped when `inputAlreadyClean_` is true.
2. **Growth of the floors and roofs:** to every opening left, such as a gap between slab pieces. Skipped when `fillMargin_` is 0 (up to the
   1e-6 m distance tolerance).

| Slab with a 2 x 3 m opening, `fillMargin_` 0, both orders | Limit 0 | Limit 2 m | No limit (older calls) |
|---|---|---|---|
| Opening drawn in one floor, internal clean runs | 480 m3 in one room | 240 + 240 | 240 + 240 |
| The same, `inputAlreadyClean_` | 480 | 480 | 480 |
| Gap between four slab pieces, internal clean runs | 480 | 480 | 480 |
| The same, `inputAlreadyClean_` | 480 | 480 | 480 |

These rooms are the same before and after the change; only the messages and the guidance changed. Every 480 m3 case now gives one
`OPENING_UNDECLARED` Warning with the size, the place and what to do; before, none. Each 240 + 240 case gives one closure Warning, as before.
What an Air panel covers gives `OPENING_KEPT` (Info) and no Warning; what it leaves uncovered is reported on its own.

**To close a gap between slab pieces, use a `fillMargin_` above 0** and a limit of at least its width. The new Warning, the component input and
the API text say so. The check looks at openings in a floor or roof. Pieces that were never merged, so passed straight to
`inputAlreadyClean_` without Clean3D, have no such opening and give no Warning.

Validation of `85a1b58` on Q4 `e32483d`, 2026-12-23, local, SAM_Solver `fd63b46`, with SAM `74c67019` and with SAM#248 (same results):

| Check | Result |
|---|---|
| New tests on the old code | 21 unit and 6 native cases failed, all on the missing message; no room or area check failed (2 native cases for older calls were added later) |
| Unit tests | 1,993 passed (24 new) |
| Native integration | 755 tests: 703 passed (10 new), the same 45 failed, 7 not run; matches the unchanged baseline |
| Grasshopper component tests | 71 of 71 (1 new: the guidance text) |
| 20 buildings, stored and reversed | 40 of 40 identical to `e92903c` |
| Softhouse with stair Air panels at 0, 0.4 m and no limit, both orders | rooms, stairs and gates identical to `e92903c` |

The hosted checks on the head are in the PR description.

## Validation

Windows x64, Release, private `APPDATA`, 2026-12-22. SAM_Solver `fd63b46`, as in the native baseline. A = Q4 `6db7e60` with SAM `74c67019`;
C = this PR with the same SAM; B = this PR with SAM#248 `8b4bb444`.

**Compatibility mode (existing calls and saved definitions)**

| Check | A | B and C |
|---|---|---|
| Unit tests | 1,882 passed | 1,957 passed (75 new) |
| Native integration | 679 passed, 45 failed, 7 not run | 691 passed (12 new), the same 45 failed, 7 not run; no difference by test name; baseline gate passes |
| 20 buildings, stored and reversed | | 40 of 40 identical to `fb1dcd0`; 38 of 40 to A |
| Softhouse, with and without its 3 stair Air panels, stored and reversed | 59 rooms | 59 rooms, gates 47/47, 48/48, 18/18 |
| Grasshopper component tests | | 70 of 70 |

The two buildings that differ from A are `Revit-home-solved-current-131panels`, both orders: its 18 Air panels are now in the Clean3D and
Extend3D output; panels and rooms after the solve are identical.

**With a limit**

| Check | 0 | 0.4 m | No limit |
|---|---|---|---|
| Softhouse with Air panels, stored / reversed | 42 / 43 rooms | 54 / 54 | 59 / 59 |
| Softhouse as supplied, stored | 42 | 51 | 59 |
| Existing native tests that newly fail | 27 | 1 | 0 |

- At 0, the 0.17 m strips beside the stair Air panels also stay open, so the storeys join there although the stairs have Air panels.
- At 0.4 the 2.856 m2 slab gap at (-2.77, 3.37, 3.48), 1.343 m wide, stays open and joins rooms until the source slab is fixed.
- The native tests call the compatibility mode, so a throwaway build forced the limit on all of them (rebuilt from `e92903c`; same counts as before the review). At 0 the failures are in
  the nine-space, tower and `Revit-home` models, which have such gaps. At 0.4 it is `Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom`
  only (a 0.9 m wide roof gap). All tests ran, including `ParameterDiscovery_TowersFixture_FindsBestConfig`, which passes at both limits.

### Stairs in the final model

All three stair Air panels are in the Extend3D output of every run. What counts is whether the solved model still has them between two
different rooms. Found by the second independent review and checked again in the saved outputs (`stairs.txt`, `gates.txt`); both orders agree.

| Limit | Rooms, stored / reversed | Stairs that separate two storeys in the final model | Room checks G1, G2, G3a |
|---|---|---|---|
| 0 | 42 / 43 | **0 of 3** | 38/47, 39/48, 5/18 stored; 39/47, 40/48, 5/18 reversed |
| 0.4 m | 54 / 54 | **2 of 3** | 43/47, 44/48, 13/18 |
| No limit | 59 / 59 | **3 of 3**, full area | 47/47, 48/48, 18/18 |

- **0:** at stairs 738 and 779 there is no room above or below; at 780 one room of 340 m3 spans both storeys. No Air panel is left in the model.
- **0.4 m:** 779 and 780 are complete. At 738 one room of 459 m3 spans both storeys, because the 2.856 m2 source slab gap at (-2.77, 3.37, 3.48),
  1.343 m wide, opens into the same two rooms. It is the only uncovered opening left at this limit, and it is reported as `OPENING_UNDECLARED`.
- In the reversed order stair 780 is two Air panels (0.133 and 5.774 m2) with the same total area, so count area, not panels.

These results are for this model only. They do not make 0.4 m or any other width a safe general value.

### Why Softhouse has 42 rooms in one order and 43 in the other at 0

The openings are not decided differently. The order of the faces changes how the slab pieces are merged, which it also does on Q4; kept
openings make the native build sensitive to that.

1. **First changed boundary:** the first-storey floor at z 3.475 in the Clean3D output. Stored order: one panel. Reversed: two, the second
   21.26 m2 at x 10.57..16.51, y -6.62..-2.89. With the same input content the areas are equal (346.36 m2). **Q4 `6db7e60` gives the same
   one or two panels.** The input content also differs by a 0.135 x 0.15 m bar (solid 5) that the step from solids to panels keeps in one order
   only; adding or removing it does not change the result for this room.
2. **Proof:** with all other extended panels unchanged, exchanging only this floor takes the reversed order from 43 to 42 rooms and gives the
   stored order the missing room (another small room then merges, so the total stays 42).
3. **Resulting rooms:** x 4.92..5.69, y 3.88..4.89, z 6.47..9.45, 2.33 m3, is a room in the reversed order. In the stored order its walls at
   y 3.877 and x 5.687 are not in the native result, and it is part of its neighbour: 115.69 = 113.36 + 2.33 m3.
4. **Adjacency:** the contacts of these two rooms with each other, with the room to the west and with the rooms below. One more contact differs, between two
   ground-floor rooms: a short wall lies at y 2.650 or 2.675, also as on Q4.
5. **Trigger:** one kept opening in the floor at z 6.475, 0.05 m wide, x 4.92..9.85, 5 mm from the wall at y 4.892. Closing it alone brings
   the room back. At a limit of 0.06 it is there in both orders, but the small room below it (2.36 m3) then differs in the same way.
   Without a limit both orders give 59 rooms, here and on Q4.

Why the native build drops those walls is not known; a sewing distance of 1 or 4 mm instead of 10 mm changes nothing. The order-dependent merge
is older than this PR and is not changed here. It stays open as a separate defect: SAM-BIM/SAM_OCCT#93 already lists the coplanar merge that
follows the input order, and the steps above reproduce its effect on rooms.

**Saved definitions in Rhino 9.1.26315 with Grasshopper, only the tested assemblies loaded**

| Case | Result |
|---|---|
| Clean3D and Extend3D saved by A (0.7.0, 0.11.0), opened here: a two-storey stair, Softhouse twice, the nine-space model | the input is absent; every output panel is identical |
| The same files saved and opened again | identical |
| The review cases (an Air panel over part of a supplied opening, a vertical one beside a wall), saved by A | the Air panels are now carried and the part they cover stays open; the 0.4 m strip is closed with one Warning. New at 0: all stays open. The vertical Air panel does not move |
| Two older tower definitions of the owner (Clean3D, Extend3D, Solve3D) | identical panels, now with their 3 closures as warnings |
| Newly placed | the input is there at 0; all openings kept, with warnings |
| Newly placed, set to 0.4 or 1000, saved and opened | the value is kept; 1000 gives the same panels as A |
| *Update component* on a saved file | the new component starts at 0, so openings stay open: this is a choice the user makes |

So a saved definition gives the same panels as before **unless it has Air panels**: those are now carried through, and what they cover in a floor
or roof stays open, where A closed it. This is intended. The second and third independent reviews recommend accepting it; the owner's decision is pending.

New tests: 75 unit tests in all (`CapOpeningTests`), 12 native (`CapOpeningIntegrationTests`: stair with and without Air at each limit, and the
SolveRooms warning for each method that cleans), 2 component contract tests.

### Reproduce

SAM, SAM_OCCT and SAM_Solver side by side, `SAM_OCCT_SKIP_NATIVE_BUILD=true`, `APPDATA`, `USERPROFILE`, `TEMP` in a private folder, and SAM's
`files/resources` in its `Documents\SAM\resources`.

```powershell
dotnet build Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release
dotnet vstest SAM.OCCT.UnitTests.dll
dotnet vstest SAM.OCCT.IntegrationTests.dll /Logger:trx
tools/ci/Compare-NativeBaseline.ps1 -Trx <trx files> -Baseline native-test-baseline.json -Inventory native-test-inventory.txt -RequireIssue -DotnetExitCode 1
```

Machine-local, not committed: `SAM-BIM/.work-occt-248-20261222` (scripts, TRX, room lists, Softhouse runs, replay tool) and the Softhouse
inputs in `SAM_daily/2026-10-25-Softthouse/handover`.

## Limits

- In the compatibility mode an undeclared real stair, shaft or atrium is still closed, now with a Warning.
- `Solve3D` has no limit input and ignores Air panels, as before. It first builds the supplied panels as they are, and then every opening stays.
  When that result is not accepted, it falls back to its own clean and extend steps without a limit. **There it closes openings that Clean3D or
  Extend3D kept**, each with a Warning: supplied ones in `SnapStage.Clean`, those between slab pieces in `Panel3DSnapSolver.FillCore`.
  `SolveRooms` with the Standard method uses `Solve3D`, so the same holds there. The `Solve3D` result alone can also join two storeys at a stair with
  an Air panel; the adjacency build that gets the carried Air panel keeps the rooms apart.
- A limit also closes a real riser that is narrower, unless it has an Air panel.
- With `fillMargin_` 0 Extend3D leaves all openings between slab pieces as supplied, each with a Warning.
- A stair at the edge of a slab is a notch, not a loop: the cap still grows into it by the fill margin. The Air panel covers the overlap.
- SAM-BIM/SAM_OCCT#112 (open draft) changes the same files. A trial merge conflicts only in `Panel3DSnapSolver.cs`. Whichever merges second
  has to rerun the native suite.

## Next step

The owner decides whether saved definitions with Air panels may change as described, then about merging this PR and SAM-BIM/SAM#248 in that order.
First: independent review of `85a1b58`, and the hosted native check on the final head has to match the baseline. It did on `90f1afa` (693 passed,
45 known failures, 7 not run), after SAM-BIM/SAM_OCCT#114 fixed the edge-count test.

Generated by Michal Dengusiak and CodeClaude
