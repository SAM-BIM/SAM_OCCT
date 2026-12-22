# Clean3D and Extend3D: `closeGapsUpTo_` decides which floor and roof openings are closed

## Status

Draft, SAM-BIM/SAM_OCCT#113. Branch `claude/cap-openings-air-q4`, base `sow/2026-Q4` at `6db7e60`. Companion of SAM-BIM/SAM#248.
Tested code: `b4d44dd`; later commits change this record only. Work started in a Codex session and was finished by Claude Code on 2026-12-22.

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
| Not covered, up to `closeGapsUpTo_` wide | closed before the cap grows | `SLAB_GAP_CLOSED`, **Warning** |
| A loop narrower than 1 mm | closed, as before | `COLLAPSED_LOOP`, Info |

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
uncovered is measured and decided on its own, and the limit 0 keeps them all. A piece that would be closed but is surrounded by the opening
stays open too, because it would be a floating island of slab; it is reported as open. `CapOpenings.Width` has the calculation and
`Width_IrregularOpenings_IsTheDiameterOfTheLargestCircleInside` these cases.

## Changes

- `CapOpenings` (new): the rule and the width.
- `Clean3D` and `Extend3D`: one new overload each with a required `closeGapsUpTo`. The existing signatures are unchanged and close everything.
  Clean3D decides about openings drawn in a supplied floor or roof, Extend3D also about those that form between slab pieces.
- `SolveRooms`: shows each closed opening once as a warning. It discarded them before.
- `OpenPanels3D` no longer repeats opening lines: it runs without the Air panels and called a kept stair closed in the Extend3D component.
- `SnappedPanel.GrowOutward`: offsets the outline only; openings keep size and position. `GrowOutwardTo` and the wall-stack caller use it.
- `Clean3D`, `Extend3D`: Air panels are carried through with the same Guid, type and outline. A horizontal one is moved onto the floor or
  roof it lies over (Softhouse: 25 mm).
- An outline with a zero-width spike (one roof in `Face3D-home`) is repaired and not grown, with a Warning. The old offset repaired it by
  accident. Growing it covers the next roof (161 panels instead of 160, 4 native tests fail), so it is left at its supplied size.
- Grasshopper: `closeGapsUpTo_` on `Clean3D` (0.7.0 to 0.8.0) and `Extend3D` (0.11.0 to 0.12.0), always shown on a new component. No GUID
  change. Openings closed by the clean step are now also warnings on the component.

No tolerance, golden value or native baseline entry was changed. `Solve3D_ManagedPath_Face3DHome_PlaneTargetRebaseline` still fails as in
the baseline, so its entry stays.

## Validation

Windows x64, Release, private `APPDATA`, 2026-12-22. SAM_Solver `fd63b46`, as in the native baseline. A = Q4 `6db7e60` with SAM `74c67019`;
C = this PR with the same SAM; B = this PR with SAM#248 `8b4bb444`.

**Compatibility mode (existing calls and saved definitions)**

| Check | A | B and C |
|---|---|---|
| Unit tests | 1,882 passed | 1,919 passed |
| Native integration | 679 passed, 45 failed, 7 not run | 691 passed (12 new), the same 45 failed, 7 not run; no difference by test name; baseline gate passes |
| 20 buildings, stored and reversed | | 40 of 40 identical to the previous version of this PR; 38 of 40 to A |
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
- The native tests call the compatibility mode, so a throwaway build forced the limit on all of them (code of `4ed00e8`). At 0 the failures are in
  the nine-space, tower and `Revit-home` models, which have such gaps. At 0.4 it is `Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom`
  only (a 0.9 m wide roof gap). All tests ran, including `ParameterDiscovery_TowersFixture_FindsBestConfig`, which passes at both limits.

**Saved definitions in Rhino 9.1.26315 with Grasshopper, only the tested assemblies loaded**

| Case | Result |
|---|---|
| Clean3D and Extend3D saved by A (0.7.0, 0.11.0), opened here: a two-storey stair, Softhouse twice, the nine-space model | the input is absent; every output panel is identical |
| The same files saved and opened again | identical |
| Two older tower definitions of the owner (Clean3D, Extend3D, Solve3D) | identical panels, now with their 3 closures as warnings |
| Newly placed | the input is there at 0; all openings kept, with warnings |
| Newly placed, set to 0.4 or 1000, saved and opened | the value is kept; 1000 gives the same panels as A |
| *Update component* on a saved file | the new component starts at 0, so openings stay open: this is a choice the user makes |

New tests: 37 unit tests in all (`CapOpeningTests`), 12 native (`CapOpeningIntegrationTests`: stair with and without Air at each limit, and the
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
- `Solve3D` has no limit input and ignores Air panels. When the supplied panels do not close by themselves, it cleans again and closes openings
  that Clean3D or Extend3D kept, with a Warning.
- A limit also closes a real riser that is narrower, unless it has an Air panel.
- With `fillMargin_` 0 Extend3D leaves all openings between slab pieces as supplied.
- A stair at the edge of a slab is a notch, not a loop: the cap still grows into it by the fill margin. The Air panel covers the overlap.
- SAM-BIM/SAM_OCCT#112 (open draft) changes the same files. A trial merge conflicts only in `Panel3DSnapSolver.cs`. Whichever merges second
  has to rerun the native suite.

## Next step

Independent review of the width limit, then the owner decides about merging this PR and SAM-BIM/SAM#248 in that order. Separate decision:
the edge-count rule in `Create.Spaces`, which keeps the native check red on Q4 and here (one test, from SAM-BIM/SAM_Solver#18).

Generated by Michal Dengusiak and CodeClaude
