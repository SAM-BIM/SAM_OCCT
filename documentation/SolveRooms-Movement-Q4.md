# SolveRooms 1.3.1 · bucketBetweenLevels_

[Draft #121](https://github.com/SAM-BIM/SAM_OCCT/pull/121) into `sow/2026-Q4` at `2cafef0`. Not merged. Tested content: `bce6a6d71a283d0182f2400d685a3c12af4de249`. It holds the review round 2 fixes on top of `c9f841f` (review round 1 fixes and the ground rule). The pushed head `f19c8b7c36b56987f02b0cd8e4b0025062981c0d` adds only this record; review round 3 found no fault to fix (scores: other buildings 9.75, Tower 9.75, TowerTilted 9.75). The bucket replaced the earlier `_maxMovement_` input and `InferStorey.cs`.

## Owner decision

No new movement concept. SolveRooms uses the existing setting `bucketBetweenLevels_` with its existing meaning: levels closer than this merge into one, and larger values can consume genuine split levels.

## Why SolveRooms needs it

Solve3D alone was measured first on fresh copies of the two S02 cavity inputs, at core defaults.

| Solve3D, both Towers | Route | Rooms / closed | Wall / slab pairs | Lower floor levels |
| --- | --- | ---: | ---: | ---: |
| 0, 0.21 and 0.37 m | raw-first | 31 / 31 | 0 / 0 | 11 |
| Forced managed, 0 | managed | 30 / 26 Tower, 25 Tilted | 17 / 10 | 3 |
| Forced managed, 0.21 | managed | 31 / 29 Tower, 28 Tilted | 19 / 10 | 2 |
| Forced managed, 0.37 | managed | 31 / 29 Tower, 28 Tilted | 19 / 10 | 1 |

Solve3D adopts its raw-first result, so the bucket has no effect and no rooms share a boundary. The managed route does not close every room. Closed counts are published room shells checked with `IsClosed`. The target is 31 closed rooms, 23 wall pairs, 10 slab pairs and one lower level.

## Use

Solve one building branch with Auto or RoomSkins. Add `_alignment_` and then `bucketBetweenLevels_` with the plus control after `_closeGaps_`. Leave `_alignment_` blank. Supply metres.

- Absent or 0 is off, so existing files keep their results. This differs from Solve3D, where the Grasshopper default is 0.21.
- Diagnostics list every merge with its source levels, target and number of moved floors and ceilings. More than four levels are given as lowest, highest and count. Heights are measured along the building axis from the lowest recovered point.
- A group that cannot merge stays as drawn. The warning gives the reason and the bucket it needs. A value is called the smallest that merges the group only after the full rebuild and all checks passed with it. At most two values are tried. Otherwise the text says that the value covers the grouping only, or why the full solve refuses it.
- To keep a floor or ceiling at its drawn height, stamp `Weight` or `MaxExtend 0` on its panels with SolverProperties. The stamp holds the height, not the step: neighbours can still move.
- Two side effects are reported as warnings: a wider step beside a sloped floor or roof, and a merged floor that passes a supplied surface left out of the rooms.
- A negative or nonfinite value, a value together with an `_alignment_` text, or a method other than RoomSkins keeps the original with a warning.

## Rules

- Only flat floors and ceilings with upright walls move. Each has its own target, so equal room heights are not needed.
- A group is every level of a connected block of rooms reached in steps no larger than the bucket. It moves as a whole or not at all, so two unstamped levels closer than the bucket never end up further apart.
- The target is the shared slab or other fixed level. Otherwise it is the level with most area among rooms on a shared slab, then the level with most area, then the lowest.
- Shared slabs, pitched roofs, ramps, leaning walls and steps inside a room stay fixed. A wall cut only because a neighbour starts or ends there is no step: the pieces of one room wall are joined before the rule is applied, and the rebuild cuts them again only where a neighbour still needs it.
- A shared slab is recognised from the recovered room pairs, also when it is not level. If a slab, floor or ceiling is out of level by more than 1e-6 m and up to SAM's existing 1 mm `MacroDistance`, its group is refused and the panel is named. A steeper shared slab counts as two fixed levels.
- Ramp feet and eaves do not take part in the grouping. A merge that widens the step beside one is accepted and reported with both sizes.
- A nearly level floor or ceiling is treated more strictly. If a merge would widen a step within the bucket beside it, the group is refused and the panel named. Nearly level means the test that the recovery already uses to read a face as level (`SkinRoom.Read`, cosine 0.9999, a fall of about 1.4 %). No number was added. Steeper falls count as slopes.
- A group is refused if it holds two fixed levels or two levels of one room, if any movement exceeds the bucket or MaxExtend (default 0.4 m), if a moving room has a Weight stamp on an affected panel, or if a room would lose its height, two rooms their shared wall, or a void between a ceiling and the floor above would close. If a room would move at both ends, both groups are accepted or neither. MaxExtend or Weight is named at once, also when the bucket is too small.
- A low wall strip between a room and the storey above its neighbour may close, because it is the step that the merge removes. This applies only if the two levels become equal and the strip is no more than 55 % of the lower room height, the overlap that the closed-skin recovery never counts as a shared wall. Diagnostics give the number of closed strips.
- Ground contact (owner decision, 2026-12-28): a merge may bring a floor down to the ground, but never lift one off it. SAM's own typing at world z = 0 m decides. A floor that becomes `SlabOnGrade` or `UndergroundSlab` is accepted and every type change is listed in Diagnostics. If a floor on or below the ground would become `FloorExposed`, its group and the groups tied to it stay as drawn with the reason, and the other groups still merge. The same direction applies to roofs (owner decision, 2026-12-28): an `UndergroundCeiling` may not become an exposed `Roof`. Wall types follow SAM. A room is reported when both its underground and its external wall area change, with the areas. A strip that only closes is not reported. Equal floor or ceiling changes share one line with the points of the rooms. The rule is one method, `ReadGround` in `LevelChecks.cs`.
- After the rebuild every room must be closed, match one original room and have the expected height and volume. Shared pairs, shared wall length in plan, slab areas and heights, and outside floor and roof areas must be unchanged, apart from closed strips. The direction along the building axis decides what is a wall, not the panel type. Otherwise the whole original result is kept.

## Design

- `LevelGroups.cs` holds the grouping, without geometry. `LevelAlignment.cs` reads and moves the room shells before OCCT splits shared faces. `LevelChecks.cs` holds the checks after the rebuild and the side-effect warnings. `StoreyAlignment.cs` keeps the replay and room checks. `WallPieces.cs` joins wall pieces. The axis for measuring levels is the area-weighted mean normal of the floors that share the most common plane direction (`LevelAxis`). It follows any tilt, however small, and stays at world z if the walls are closer to that. The recovery itself keeps `BuildingUp`, so bucket 0 is unchanged. The explicit text modes keep `ResolveUp` and their behaviour.
- `LevelFrame.GroupFrames` is not reused and not changed. It compares each level only with the largest one. In the forced managed Tower solve at 0.21 it moved the level at 0.343 m to 0.040 m and left the next level at 0.443 m (above the lowest input point), so a 0.100 m difference became 0.403 m. It also groups frames already merged in a fixed 0.15 m band. A unit test records the difference.
- `RoomVolume.cs` measures volumes from the polygon loops relative to a corner of the room. SAM `Shell.Volume` sums from the world origin: its relative error is 8e-7 at the origin, 2e-5 at 1 km and 1e-2 at 500 km, against the check limit of 1e-6. The limit is unchanged. The explicit `Storey`, `Roof` and `Floor` texts use the same measure. Shared wall lines are also compared from a local point.
- The outline route of RoomSkins (rooms whose outside edges already meet) uses the same rules. Its rooms are closed only after the first build, so the level rules read that result and build once more. Explicit `Storey` texts still refuse there.
- No new thresholds. Heights compare within the existing 1e-6 m. No changes to Clean3D, Extend3D, Solve3D, global tolerances or the native library. The component GUID and the existing inputs, their order and their defaults are unchanged.

## Results

Library runs on fresh copies in Release. Each Tower case has 31 closed rooms and the same 23 wall and 10 slab pairs as the original.

| Bucket (m) | Tower | TowerTilted |
| --- | --- | --- |
| 0 | Original, 11 lower levels | Same |
| 0.1, 0.22, 0.3626 | Original kept, 0.362691 m reported | Same |
| 0.362691, 0.363, 0.37 | One lower level, local 0 and 3.010 m, +29.6127 m³ | Same, +29.6127 m³ |
| 0.37, reversed and shuffled | Same as 0.37 | Same as 0.37 |
| 5 | Original kept | Not run |

- Nineteen of 21 lower rooms move, at most 362.691 mm. No step across a shared wall grows and the ten upper rooms keep their levels.
- Tower rounded to 0.1 mm and 1 mm gives the same decisions (measured at `b3a5a7f9`).
- Face3D Home uses the Standard method and is unchanged. The warning names the method and that RoomSkins is required.

Review round 1 fixes. Each point was reproduced on `6d57121` first.

| Point | Before | Now |
| --- | --- | --- |
| Model moved or rotated | Both Towers refused from 10 or 20 m away | Merged at 10 m, 100 m, 1 km and (500000, 200000), and rotated. The Towers fixture merged in all 24 rotated poses, two 30-room models with pitched roofs in all 48 runs |
| Noise of 0.4 micrometres per vertex, Tower | Seeds 7, 12, 14 and 19 merged to a ceiling at 3.170 m silently | 23 seeds (1 to 15, 17 to 24): 18 merged to 3.010 m, 5 refused with the slab named (7, 12, 14, 19, 22) |
| Suggested bucket | 61 of 73 failed | None failed in the random and named models that gave a suggestion |
| Refused by the volume check, random models | 40 of 178 runs in the review | 0 of 104 runs |
| Three Generic models | Never evaluated | Evaluated. Generic-SplitLevels merges its 0.15 m step, the other two have nothing to merge |
| Tower with its lowest floor from z = 0.05 to -0.4 m | Refused from 0.001 to -0.363 m | Merged at all ten positions tried, and TowerTilted lowered by 12 and 20 m across z = 0 |
| Ramp foot, passed surfaces | Not mentioned | Reported. Tower names 20 surfaces, 661.17 m², up to 195.8 mm |

Review round 2 fixes. Each point was reproduced on `c9f841f` first.

| Point | Before | Now |
| --- | --- | --- |
| Outline models, 60 at 0.21 and 0.37 m | 16 merged fully, 20 partly, 84 refused | 114 merged fully, 6 refused by the ground rule. All 120 runs decide like the same rooms drawn as closed skins |
| Shared wall after a merge | Stayed cut at the old level | One piece |
| Tower floor or ceiling 1.1, 2 and 20 mm out of level | The step beside it grew from 1.1 to 200.8 mm | Group refused, panel named, as at 0.9 mm |
| TowerTilted, noise 0.1 micrometre, six id sets | 5 of 6 merged | 6 of 6 |
| TowerTilted, noise 0.4 micrometre, ten cases | 1 merged fully | 6 merged, 4 kept with the uneven slab named |
| Tilt of 0.0001 to 0.08 degrees | Refused as sloped | Merged |
| Generic-SplitLevels tilted 0.15 rad | Refused with an untrue reason | Merged at all twelve plan angles tried, with correct types |
| 17 models in 12 positions | 200 of 204 decisions equal | 204 of 204, including northing 6,200 km |
| Messages | MaxExtend hidden, blank wall lines, rooms not identified, long lists | Corrected |

- Bucket 0 gave the same panels, types and messages as `c9f841f` on 120 generated models, compared by hash. One of them has random panel ids and was compared with fixed ids.
- Run time is unchanged at 95 rooms (4.8 s off, 11.8 s on). A refused group adds the trial, about 1.1 s on Tower. At most two trials run. With the round 2 fixes the same model took as long as with `c9f841f`, both measured on a busy machine.

Review round 3 (independent, 2026-12-28). Machine-local evidence: `C:\Users\michal\Documents\GitHub\SAM-BIM\review121\round3\<generic|tower|tilted>\REPORT.md` and their scripts and logs; outside Git.

- No fault was reproduced that needed a code change. All three reports say merge (scores 9.75 / 9.75 / 9.75).
- Other buildings: 60 outline models and the same rooms as closed boxes gave 114 merged and 6 ground refusals each, identical decisions; `O-a..O-f` merge including the larger room higher; 204 of 204 pose decisions equal; bucket 0 equal to Q4 on 295 models (two random-id cases compared with fixed ids); 20+ ground refusals true; full Grasshopper chain on 7 models gave 0 Check errors or warnings. 6 rolled-back runs were the known small-piece limit; 6 wall-area changes that are not an exchange (0.07-0.19 m²) are not listed, as the record states.
- Low wall strips that close when levels merge are right (the rooms then meet only at an edge); the message count matched my own lost wall-pair count in all 48 runs that closed strips (1 to 9 per run).
- WallPieces: joins coplanar pieces split horizontally; does not join pieces 0.05 mm out of line, with a gap or side by side; a face with a hole stops the join. Input walls split into two panels give no rooms at bucket 0, so different constructions cannot reach the join. Input faces with holes are refused before any merge; Tower/TowerTilted have no faces with holes.
- Nearly level floors (0.2-1.3 %) refuse the group that would widen a step from 0 to 80 mm and name the panel; real slopes 2 % and 8 % merge and report the widening.
- Tower: uneven 0.1, 0.9, 1.1, 2 and 20 mm now refuse with the panel named; MaxExtend is named at once; ground lines identify rooms; rotated and rounded no-room cases are stated. TowerTilted: id-noise sets 12 of 12 merged at 0.1 and 0.4 µm; tilts 0.0001-0.5°, 85° and 89° merge; wall ground areas are reported. Both chains rerun in Rhino 9 on the round 3 build: 0 Check errors, 7 messages, 0 unassigned spaces.
- Remaining observations (not blocking): wall area that appears or disappears without an exchange is not listed in Diagnostics; strip closure names no rooms; 0.8 µm noise on TowerTilted gives no rooms at bucket 0 (recovery, not this PR).

## Limits

- The setting does not detect intent. A deliberate step smaller than the bucket is merged and reported unless it is stamped.
- Steps larger than the bucket remain, but their size can change because each side may align to its own level.
- The ground rule covers the case in which the level with most area lies above a smaller floor on the ground. That group is refused, not aligned down. In a tilted building the rule is applied to the area of each floor at or below z = 0 m.
- The bucket is tried only after the unmerged model has given valid rooms. Drift that stops RoomSkins itself stays unsolved: for example neighbours 0.005 to 0.2 mm apart, or one stacked column 1 mm higher than the next. This is Q4 behaviour and not part of this PR.
- TowerTilted with coordinates rounded to 0.01 mm or coarser gives no rooms at any bucket. Rounded to 1 micrometre it solves, but the lower storey is kept because its floors and slabs are 0.001 mm out of level. The message names them. The upright Tower merges with 0.1 mm and 1 mm rounding in the drawn direction.
- Panels below 0.001 m² are dropped by `Create.AdjacencyCluster` (`minArea`, default `MacroDistance`), which `FinishRooms` relies on. The room is then open and is reported as having lost its enclosure or interior point. It happens when a level passes a sloped edge within about 14 mm at a slope of 1 in 10, or when flat neighbours differ by less than about 0.25 mm. A merge can cause it as well. The original is then kept. This is older code and needs its own PR: the review found that keeping all pieces is not a complete fix.
- Outline models tilted by about 0.15 rad or more have wrong panel types at bucket 0, for example walls typed as `FloorInternal`, `FloorExposed` or `Roof`. `RecoverSupportedOutlines` leaves the types to the world z convention. This is older code and needs its own PR. A merged result is typed by the building axis, so types can change when a bucket merges levels, and Diagnostics say so.
- Noise above about 0.1 micrometre can still make a refusal depend on the panel ids, because the recovery places its shared planes by one selected normal. The group is kept and the slab named. No wrong level was accepted. At 0.8 micrometres per corner TowerTilted gave no rooms at bucket 0 in all six seeds tried.
- These give no rooms at any bucket, as on Q4: the upright Tower turned in plan (17.3, 33, 45 and 61.7 degrees) and then rounded, in most cases from 0.1 mm; Tower tilted 5 or 20 degrees and rounded to 1 micrometre; a pitched room whose low eave faces a neighbour; an L-shaped room with another room in its notch; and split plots with several storeys when a storey touches two storeys next door.
- An installed 1.3.0 add-in opens a file saved with this input but ignores the value without a message.
- Input stamped throughout with Weight, for example Clean3D output, stays as drawn.
- One courtyard case (four rooms round a void) was checked with a local probe only and merged correctly.
- Rhino 9: the review ran both Towers at 0 and 0.37 on the `bce6a6d` build and the round 3 canvas chain. Both gave 31 rooms, 23 shared walls, 10 slab panels and no component errors; Check gave 0 errors and 7 messages. Evidence is machine-local in `review121\round3\harness\test-results.txt`, `round3\tower\logs\canvas-main.log` and `round3\tilted\gh\chain-TowerTilted.log`. No thermal check has been run.

## Repository checks

Release on Windows using staged SAM `74c67019`, SAM_Solver `a208875b` and the existing Q4 native runtime in build. Run from the repository with those sibling builds and an isolated APPDATA.

```powershell
$env:APPDATA = (New-Item -ItemType Directory (Join-Path $env:TEMP ([guid]::NewGuid()))).FullName
$env:SAM_OCCT_SKIP_NATIVE_BUILD = 'true'
foreach ($suite in 'Unit','Grasshopper','Integration') {
    $project = "Testing/SAM.OCCT.$($suite)Tests"
    dotnet build $project -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
    if ($LASTEXITCODE) { throw 'Build failed' }
    dotnet test $project -c Release --no-build -m:1 --logger "trx;LogFileName=$suite.trx" --results-directory $env:APPDATA
    if ($suite -eq 'Integration') {
        ./tools/ci/Compare-NativeBaseline.ps1 -Trx "$env:APPDATA/Integration.trx" -Baseline "$project/native-test-baseline.json" -Inventory "$project/native-test-inventory.txt" -DotnetExitCode $LASTEXITCODE
    } elseif ($LASTEXITCODE) { throw 'Test failed' }
}
```

- New: `LevelGroupsTests`, `RoomVolumeTests` and `WallPiecesTests` (unit) and `RoomLevelBucketIntegrationTests` (90 native cases, added to the inventory). They replace the earlier movement tests that expected partial alignment and refusals by numeric pattern. `RoomWorkflowTests` and `SolveRoomsTests` cover invalid values, conflicts and the input's position, name and default.
- Local results on the tested content: 2,532 unit and 71 Grasshopper tests passed. Native: 1,023 results, 1,002 passed, 14 known failures, 7 known non-executions. The baseline comparison matches with no edits. Eight known failures report different values from the stored messages, as before. The native suite ran as ten separate filtered processes.
- Machine-local probe programs and logs are in `bucket-evidence` in the shared notes folder of the work sessions and are outside Git. The repository tests repeat the Tower, precision, shape and refusal cases.
- Hosted checks on `f19c8b7` (2026-12-28): `spdx` and `build` passed; `native` was still running when this record was written. No open review or comment on #121.
- Next step: owner approval, merge #121 into `sow/2026-Q4`, then the `PROJECT_PROGRESS.md` closeout on `sow/2026-Q4`. `PROJECT_PROGRESS.md` is not changed on this branch.
