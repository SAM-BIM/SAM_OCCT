# Stepped walls keep the floor or ceiling they were drawn against

Status: draft PR `claude/stepped-wall-caps-q4`, on top of SAM-BIM/SAM_OCCT#112 (`f7db0ec`). Not merged. The owner decided on 2026-12-24 that this fix is a separate PR and not part of #112. No golden value and no native baseline entry is changed. **Next step: independent review, after #112.**

Tested code: `c1339f1`, with SAM `74c67019` and SAM_Solver `a208875b`. Later commits change only this record.

## Problem

Clean3D joins walls of different height that stand close together into one wall. That wall has a stepped top or base. Extend3D then reads one height for the whole wall, its highest or lowest point. When that point already meets the ceiling or floor, the wall is skipped, and the part behind the step stays short. The gap opens the rooms on both sides, or lets them run together.

In two-level tilted the drawn walls 49 (top 0.977) and 125 (top 0.871) become one wall under a ceiling at 0.911. Two stretches, 0.291 and 0.509 m wide, stay 40 mm short, and two rooms are lost.

## Rule

After the normal extend to floors and ceilings, `SteppedWallContact` looks at each level edge that lies behind a step. It is taken to a floor or ceiling, plus the usual overshoot, only when all of these hold:

- in the drawing, a source wall of this wall ends on a source of that floor or ceiling, on this stretch (10 mm);
- the floor or ceiling is no farther away than a level is allowed to move;
- the new outline is a valid face that adds exactly the expected area. Openings are kept.

A short strip beside such a contact (no wider than the clean stage moves a wall) follows the nearest contact. When two levels are equally near, it is left alone. A part drawn short of its ceiling, a door notch and a set-back are never closed.

The rule needs the drawn sources. It does nothing on the paths that do not carry them: directional growth, input that was cleaned in a separate step, and models tilted by more than the clean stage turns upright (20 degrees). Each change is recorded as an extend record with the target `cap-source-contact`.

## Rooms

Forced managed solve, 11 models, bands 0 and 0.21, five poses each (as stored, reversed, moved, turned 30 degrees, tilted 20 degrees): 110 cases, compared with the closed volumes of the drawing.

| 110 cases together | Q4 `6bed6dd` | #112 `f7db0ec` | This branch |
|---|---|---|---|
| Drawn volumes missing | 364 | 76 | 49 |
| Drawn volumes joined | 4 | 18 | 8 |
| Spaces refused (55 cases, band 0) | 1 | 4 | 1 |

Against #112, 22 cases have fewer missing or joined volumes and the other 88 are identical in rooms, volume and spaces. No case is worse.

| Model, band 0 | #112 | This branch |
|---|---|---|
| Two-level tilted, stored, reversed, moved, turned (also band 0.21) | 42 of 44 | 44 of 44 |
| Towers, all five poses | 28 rooms, spaces refused in three poses | 30 rooms, 30 spaces |
| Corrected Tower, all five poses | 29 rooms | 30 rooms |
| Corrected tilted Tower | 26 to 29 rooms | 26 to 30 rooms |

Without the condition on the drawing, Revit-home gains two invented rooms (114.65 and 2.46 m3), because one of its stepped walls is drawn 0.2 m above the floor. A test holds that case.

## Checks on `c1339f1`

| Check | Result |
|---|---|
| Unit tests | 2318 passed (21 new) |
| Native, full | 895: 822 passed, 66 failed, 7 not run |
| Against the hosted run of #112 (67 failed) | No test fails that passes there. `Solve3D_TwoLevelTilted_ReportsEveryMergeRevertInDiagnostics` (band 0) passes again |
| Native baseline, unchanged | 52 changed expectations (#112: 53), 31 known failures now pass, no missing or unlisted test |
| Grasshopper | 59 passed and 12 skipped without native. With native 67 passed and 4 failed: the Towers pins that also fail on #112, now with 30 rooms |
| Solve time, whole program, band 0.21, median of 3 | Two-level tilted 38.9 to 23.4 s, Towers 22.9 to 20.2 s, Home about 7.2 s on both. Each time includes the same start-up work, so only the difference counts |

## Existing tests that changed

No golden value was changed. Three tests describe rooms that were lost at a stepped wall:

- `Spaces_PanelOrder_EveryResolvedRoomBecomesASpace`, two-level tilted reversed: 44 spaces instead of 42.
- `Solve3D_TowersForcedManaged_NamesEveryDrawnVolumeWithoutARoom`: the two missing rooms are still named. The joined rooms are now apart and the cavity S-02 is kept, so the test now requires that nothing else is named.
- `Spaces_...ForcedManaged_CreatesSpacesWithAWarningForTheLostRooms` uses Towers, because two-level tilted no longer loses a room.

As a result no native test sees the message for joined rooms any more (`DrawnVolumesMerged`). Unit tests still cover it. None of the repository models compared here joins drawn rooms any more.

## Open

1. **Towers still misses two drawn rooms at band 0** (111.8 m3 at (27.05, -21.49, 13.87) and 88.4 m3 at (6.79, -20.56, 13.85)). The first is open at a 0.10 x 0.18 m notch in a joined floor. That is another cause and is not part of this PR.
2. **The corrected tilted Tower still depends on the pose.** Two of its ten cases remain worse than Q4, as on #112: tilted by a further 20 degrees at band 0 (5 missing, Q4 4), and as stored at band 0.21 (5 joined, Q4 4 missing). As stored at band 0, its spaces are still refused.
3. **The re-pins of #112 come first.** This PR changes the same Towers and two-level tilted values once more.

## Files

- New: `SteppedWallContact.cs`, `SteppedWallContactTests.cs`, `SteppedWallContactIntegrationTests.cs`, this record.
- Changed: `ConditionStage.cs` (calls the rule after the extend), `SnappedPanel.cs` (`ReplaceOutline`), `ResidualContactClosure.cs` (one method made internal), the two test files above and `native-test-inventory.txt`.

## Merge order

The branch contains the commits of #112, so the PR is opened against `claude/93-motion-stable-panels-q4`. After #112 merges, change the base to `sow/2026-Q4`, and only then delete the branch of #112. The build and native workflows run for `sow/**` bases only: until the change of base, only the SPDX check runs on this PR.

## Reproduce

```
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter "FullyQualifiedName~SteppedWallContact"
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --logger "trx;LogFileName=native.trx"
tools/ci/Compare-NativeBaseline.ps1 -Trx native.trx -Baseline Testing/SAM.OCCT.IntegrationTests/native-test-baseline.json -Inventory Testing/SAM.OCCT.IntegrationTests/native-test-inventory.txt
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release
```

The native library is required. APPDATA, TEMP and TMP were private folders. Machine-local evidence is in `.work-occt-93-20261222`: `mrg/rs` (test results), `r3/out/step` and `r3/out/112b` (the 110 cases, summed by `r3/sum.js`), `twolevel/Report.md` (diagnosis). The two corrected Tower models are not in the repository.
