# Stepped walls keep the floor or ceiling they were drawn against

Status: draft PR SAM-BIM/SAM_OCCT#117, branch `claude/stepped-wall-caps-q4`, on top of SAM-BIM/SAM_OCCT#112 (`cc6366b`, merged into this branch). Not merged. The owner decided on 2026-12-24 that this fix is a separate PR and not part of #112. No golden value and no native baseline entry is changed. The first review (2026-12-24) asked for changes; they are answered below. The independent review (2026-12-24, head `d4fad7b`) recommends approval with conditions. Its missing test for the rebuild rule is added. **Next step: the owner wants the endless run of `Create.Spaces` that the review found on one random building fixed first (separate branch); then the owner's approval, then the merge order below.**

Tested code: `ffd2721`, with SAM `74c67019` and SAM_Solver `a208875b`. Later commits change only this record.

## Problem

Clean3D joins walls of different height that stand close together into one wall. That wall has a stepped top or base. Extend3D then reads one height for the whole wall, its highest or lowest point. When that point already meets the ceiling or floor, the wall is skipped, and the part behind the step stays short. The gap opens the rooms on both sides, or lets them run together.

In two-level tilted the drawn walls 49 (top 0.977) and 125 (top 0.871) become one wall under a ceiling at 0.911. Two stretches, 0.291 and 0.509 m wide, stay 40 mm short, and two rooms are lost.

## Rule

After the normal extend to floors and ceilings, `SteppedWallContact` looks at each level edge that lies behind a step. It is taken to a floor or ceiling, plus the usual overshoot, only when all of these hold:

- in the drawing, a source wall of this wall ends on a source of that floor or ceiling, on this stretch (10 mm);
- the floor or ceiling is no farther away than a level is allowed to move;
- the new outline is simple and adds exactly the expected area. Openings are kept.

The contact ends where it ends in the drawing. It is carried further only when a crossing wall was drawn at that end and Clean3D moved that wall along; the contact then ends where the wall stands now. Without such a wall nothing is closed: a gap, a slot or a strip in the drawing stays open, however narrow. A part drawn short of its ceiling, a door notch and a set-back are never closed.

If the added parts together would make the outline cross or touch itself, each part is tried by itself. The part that does not fit is left and reported; the others are kept.

The rule needs the drawn sources. It does nothing on the paths that do not carry them: directional growth and input that was cleaned in a separate step. Models tilted by more than 20 degrees are covered since #112 turns them upright. Each change is recorded as an extend record with the target `cap-source-contact`.

## Answers to the review

| Finding | Cause | Now |
|---|---|---|
| Rooms invented at gaps of 11 to 19 mm | The code used 20 mm, this record said 10 mm | 10 mm, also at 1 km and 1000 km from the origin. Gaps of 9 and 10 mm still count as contact |
| Contact borrowed across a gap, slot or strip | Closeness alone was taken as proof | A moved crossing wall is required (see Rule) |
| Outline that crosses itself was accepted | `Face3D.IsValid` does not look for it | Refused and reported |
| Corrected Tower: rooms lost, joined or overlapping in some positions | See below | 30 of 31 drawn rooms in every position tried |
| No native test of the message for joined rooms | The models no longer join any | Test with two 36 m3 rooms that become one of 72 m3 |

**Corrected Tower.** The upright model was put right by the changes to the rule. In the tilted one, the walls and floors after Extend3D were right, and the kernel built the right 30 rooms in each of the five positions checked. The rooms were lost afterwards, for two reasons that do not come from the stepped-wall rule and also act on #112:

1. One room is closed for the kernel, but its corners as plain points differ by up to 1.7 mm. The solver took it as open, and with it the whole model, and ran the repair for open models. That gave 0 to 34 rooms, depending on position and panel order. A room without free edges now counts as closed (`ResolveStage`). The closed rooms are also kept when the merge of faces in one plane has to be undone.
2. Input faces that bound no room are added back at the end. The recount with them could give fewer rooms, or the same number with one false room of 3747 m3. The closed rooms are now reported in both cases, and a rebuild with fewer rooms is not taken (`Panel3DSnapSolver`).

Repository Towers shows the same fault when tilted by 8, 12 and 15 degrees (0, 27 and 28 rooms before, 30 now). These three are tests.

## Rooms

Forced managed solve, 11 models, bands 0 and 0.21, five poses each (as stored, reversed, moved, turned 30 degrees, tilted 20 degrees): 110 cases, compared with the closed volumes of the drawing.

| 110 cases together | Q4 `6bed6dd` | #112 `eaf2c6c` | This branch before the review | This branch |
|---|---|---|---|---|
| Drawn volumes missing | 364 | 67 | 49 | 30 |
| Drawn volumes joined | 4 | 18 | 8 | 0 |
| Spaces refused (55 cases, band 0) | 1 | 4 | 1 | 2 |

Against #112, 30 cases have fewer missing or joined volumes and the other 80 are identical in rooms, volume and spaces. No case has more.

| Model | #112 | This branch |
|---|---|---|
| Two-level tilted, all ten cases | 42 of 44 | 44 of 44 |
| Towers, band 0, all five poses | 28 rooms, spaces refused in three | 30 rooms, 30 spaces |
| Corrected Tower, band 0, all five poses | 29 rooms | 30 rooms, 30 spaces |
| Corrected tilted Tower, band 0 | 27 to 29 rooms | 30 rooms in all five; spaces 30, 30, 28 and twice refused |
| Corrected tilted Tower, band 0.21 | 28 to 30 rooms | 31 of 31 in all five |

A further 24 solves at band 0 (Towers and both corrected Towers; tilted by 8, 9.4, 12, 15 and 25 degrees about Y, by 20 about X, turned 17 degrees, and as stored) all give 30 rooms of the right total volume. In 13 of them, all of tilted models, the spaces are refused (11) or incomplete (28 and 29 of 30), see Open.

Without the condition on the drawing, Revit-home gains two invented rooms (114.65 and 2.46 m3), because one of its stepped walls is drawn 0.2 m above the floor. A test holds that case.

## Checks on `ffd2721`

| Check | Result |
|---|---|
| Unit tests | 2355 passed |
| Native, full | 909: 836 passed, 66 failed, 7 not run |
| Against this branch before the review, and against #112 (`eaf2c6c`, 67 failed) | No test fails that passes there. `Solve3D_TwoLevelTilted_ReportsEveryMergeRevertInDiagnostics` (band 0) passes again |
| Native baseline, unchanged | 52 changed expectations (#112: 53), 31 known failures now pass, no missing or unlisted test |
| Grasshopper | 59 passed and 12 skipped without native. With native 67 passed and 4 failed: the Towers pins that also fail on #112, now with 30 rooms |
| Solve time, whole program, band 0.21, median of 3, against #112 | Two-level tilted 15.6 to 9.2 s, Towers 9.1 to 9.2 s, Home 1.6 to 1.6 s |

## Existing tests that changed

No golden value was changed. In this branch's own unit tests, the strips that are closed now have the moved crossing wall that proves the contact, and the same strips without it must stay open.

Three tests describe rooms that were lost at a stepped wall:

- `Spaces_PanelOrder_EveryResolvedRoomBecomesASpace`, two-level tilted reversed: 44 spaces instead of 42.
- `Solve3D_TowersForcedManaged_NamesEveryDrawnVolumeWithoutARoom`: the two missing rooms are still named. The joined rooms are now apart and the cavity S-02 is kept, so the test now requires that nothing else is named.
- `Spaces_...ForcedManaged_CreatesSpacesWithAWarningForTheLostRooms` uses Towers, because two-level tilted no longer loses a room.

None of the repository models compared here joins drawn rooms any more, so the native test of that message builds its own two rooms.

## Open

1. **Towers still misses two drawn rooms at band 0** (111.8 m3 at (27.05, -21.49, 13.87) and 88.4 m3 at (6.79, -20.56, 13.85)). The first is open at a 0.10 x 0.18 m notch in a joined floor. That is another cause and is not part of this PR.
2. **Spaces are still refused or incomplete for some tilted Towers, although all 30 rooms are there.** The check before the spaces counts free edges of all faces together, and the 1.7 mm corner and the faces that bound no room can trip it. As stored, the corrected tilted Tower gives 28 of 30 spaces: two rooms are taken as outside, with an Info message only. On #112 the same model is refused as stored. This is a separate cause and needs its own change.
3. **The re-pins of #112 come first.** This PR changes the same Towers and two-level tilted values once more.

## Files

- New: `SteppedWallContact.cs`, `SteppedWallContactTests.cs`, `SteppedWallContactIntegrationTests.cs`, this record.
- Changed: `ConditionStage.cs` (calls the rule after the extend), `SnappedPanel.cs` (`ReplaceOutline`), `ResolveStage.cs` and `Panel3DSnapSolver.cs` (closed rooms are kept), `ResidualContactClosure.cs` (one method made internal), the test files named above, `ConsolidationRebuildGateTests.cs` and `native-test-inventory.txt`.

## Merge order

The branch contains the commits of #112, so the PR is opened against `claude/93-motion-stable-panels-q4`. The owner decided on 2026-12-24 that this PR merges first, into that branch, and #112 then into `sow/2026-Q4`, so that both reach Q4 together: on #112 alone, Towers (forced managed, band 0.21) loses every room in some tilted poses. The build and native workflows run for `sow/**` bases only, so they first run on the combined code in #112, after this merge; there they must pass before #112 merges.

## Reproduce

```
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter "FullyQualifiedName~SteppedWallContact"
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --logger "trx;LogFileName=native.trx"
tools/ci/Compare-NativeBaseline.ps1 -Trx native.trx -Baseline Testing/SAM.OCCT.IntegrationTests/native-test-baseline.json -Inventory Testing/SAM.OCCT.IntegrationTests/native-test-inventory.txt
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release
```

The native library is required. APPDATA, TEMP and TMP were private folders. Machine-local evidence is in `.work-occt-93-20261222`: `mrg/rs6` (test results), `r3/out/s117` and `r3/out/t112` (the 110 cases, summed by `r3/sum.js`), `r5` (review probes and extra poses), `twolevel/Report.md` (diagnosis). The two corrected Tower models are not in the repository.
