# Extend3D: stairs declared by Air panels stay open, slab gaps are closed visibly

## Status

Draft, SAM-BIM/SAM_OCCT#113. Branch `claude/cap-openings-air-q4`, base `sow/2026-Q4` at `6db7e60`. Companion of SAM-BIM/SAM#248.
Tested code: `2d28d3b`; later commits change this record only. Work started in a Codex session and was finished by Claude Code on 2026-12-22.

**Merge order: this PR first, then SAM-BIM/SAM#248.** The results are the same with and without #248, so this PR does not wait for it.
Not merged, not marked ready: the owner decides.

## Why

`Extend3D` grew each floor and roof with SAM's `Face2D.Offset`, which lost every hole. That filled real stairs and hid gaps in the source
slabs, silently. SAM#248 corrects the offset, and then three Softhouse stairs open without a boundary and one source gap joins two storeys.

## The rule

Geometry alone cannot tell a stair from a gap between two slab pieces: both are the same loop once the pieces are merged. So the input has
to say it, and it already can: a stair void is an `Air` panel (owner decision of 2026-10-13, `HouseAirAndAtticIntegrationTests`).

| Loop in a floor or roof | Result | Message |
|---|---|---|
| An Air panel on that level covers it | stays open, cut to the Air panel; the rest of the loop is closed | `OPENING_KEPT`, Info |
| No Air panel | closed before the cap grows (it was closed before too, silently) | `SLAB_GAP_CLOSED`, **Warning** with area and position |
| Narrower than 1 mm | closed | `COLLAPSED_LOOP`, Info |

"On that level" is the solver's own level rule: within 5 degrees, and within 0.15 m or `bucketBetweenLevels` if that is larger.

**Rejected: leave every opening without an Air panel open.** Measured on the first version of this branch: 27 native tests newly fail. Rooms
are lost in the nine-space model, the towers and `Revit-home`, where the source slabs have such gaps.

## Changes

- `CapOpenings` (new): the rule above.
- `SnappedPanel.GrowOutward`: offsets the outline only; openings keep size and position. `GrowOutwardTo` and the wall-stack caller use it.
- `Clean3D`, `Extend3D`: Air panels are carried through with the same Guid, type and outline. A horizontal one is moved onto the floor or
  roof it lies over (Softhouse: 25 mm). Clean3D keeps a supplied slab opening only when an Air panel covers it, and warns when it closes one.
- An outline with a zero-width spike (one roof in `Face3D-home`) is repaired and not grown, with a Warning. The old offset repaired it by
  accident. Growing it covers the next roof (161 panels instead of 160, 4 native tests fail), so it is left at its supplied size.
- Grasshopper: only the `_panels` descriptions of `Clean3D` and `Extend3D`. No GUID, parameter or version change: both carry the unreleased
  minor bump already on Q4 (0.7.0 and 0.11.0).

No tolerance, golden value or native baseline entry was changed. `Solve3D_ManagedPath_Face3DHome_PlaneTargetRebaseline` still fails as in
the baseline, so its entry stays.

## Validation

Windows x64, Release, private `APPDATA`; Softhouse in Rhino 9.1. Same SAM_Solver `fd63b46`, native bridge, fixtures and settings everywhere.

| Check | A: Q4 today | C: SAM `74c67019` + this PR | B: SAM#248 `8b4bb444` + this PR |
|---|---|---|---|
| Unit tests | 1,882 passed | 1,900 passed | 1,900 passed |
| Native integration | 679 passed, 45 failed, 7 not run | 683 passed (4 new), the same 45 failed, 7 not run | 683 passed (4 new), the same 45 failed, 7 not run |
| By test name against A | | no difference; baseline gate passes | no difference; baseline gate passes |
| 20 buildings, stored and reversed | | 38 of 40 identical | 38 of 40 identical |
| Softhouse, 392 solids as supplied, stored / reversed | 59 / 59 rooms | 59 / 59, same volumes as A | same as C |
| Softhouse with the 3 gbXML stair Air panels, stored / reversed | 59 / 59, stairs filled, 0 Air | **59 / 59, stairs open, Air kept** | same as C |
| Softhouse gates G1, G2, G3a | 47/47, 48/48, 18/18 | same in all runs | same in all runs |

- **The two different buildings** are `Revit-home-solved-current-131panels`, both orders: its 18 Air panels are now in the Clean3D and
  Extend3D output. Its solved panels and rooms are identical. Tower and Tilted Tower: identical, 32 closed rooms, 9,712.822 m3.
- **Softhouse stairs:** 5.714, 5.742 and 5.907 m2 open, equal to the reference, each an Air boundary between two closed rooms, in both orders.
- **Softhouse gap** above Circulation 1 (the red area in the inspection model): 2.856 m2 closed with a Warning at (-2.77, 3.37, 3.48). The
  reference has a floor there. All 11 gaps closed in that run lie on a floor of the reference; none is an opening. Without the Air panels the
  same run also closes the three stairs, each with a Warning.
- Grasshopper component tests: 68 of 68 (outside Rhino). SAM tests at `8b4bb444`: 4,680 of 4,680.
- New tests: 18 unit (`CapOpeningTests`), 4 native (`CapOpeningIntegrationTests`, a two-storey box with a stair). The 4 native ones fail on A.

| Assembly | SHA-256 |
|---|---|
| `SAM.Geometry.OCCT.Solver.dll` | `5588359d881f7bf4758fd71f8c31cda0a22ac9c000522958ebd57b142e7cbb34` |
| `SAM.Analytical.OCCT.Solver.dll` | `9ad76b91769ab70bfd8604a77f212e8249dd2cd7cebb5da078ff95ed7ebc7202` |
| `SAM.Geometry.dll`, C / B | `3b7a6dbe5565d43d8d4c7712d5aeddc29969c0848e50df175084b8044cac7d93` / `8bf15a93bc75d68a7ae59ecd6fc6a64cf2b5c432b9c52393a2def7c0731ea70d` |
| `SAM.Occt.Native.dll` | `b40d3d282cc8d3b2b701773ff8d866e236a038b0bca727875d0d61e9d3738b19` |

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

- An undeclared real stair or shaft is still closed, as before, now with a Warning that says to add an Air panel.
- `Solve3D` ignores Air panels, as before: it closes the opening, and the Grasshopper component passes the Air panel on.
- A stair at the edge of a slab is a notch, not a loop: the cap still grows into it by the fill margin. The Air panel covers the overlap.
- SAM-BIM/SAM_OCCT#112 (open draft) changes the same files. A trial merge conflicts only in `Panel3DSnapSolver.cs`. Whichever merges second
  has to rerun the native suite.

## Next step

Independent review. Owner: confirm the rule for openings without an Air panel, then merge this PR and SAM-BIM/SAM#248 in that order.

Generated by Michal Dengusiak and CodeClaude
