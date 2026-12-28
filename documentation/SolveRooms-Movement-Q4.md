# SolveRooms 1.3.1 · bucketBetweenLevels_

[Draft #121](https://github.com/SAM-BIM/SAM_OCCT/pull/121) into `sow/2026-Q4` at `2cafef0`. Tested content: `b3a5a7f9624dfd6efb4bf3a08d474f116b64d631` (local, not pushed). Not merged. The change below replaces the earlier `_maxMovement_` input and `InferStorey.cs` of this PR, which an independent review on 2026-12-28 returned as Revise.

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
- Diagnostics list every merge with its source levels, target and number of moved floors and ceilings. Heights are measured along the building axis from the lowest recovered point.
- A group that cannot merge stays as drawn. The warning gives the reason and the smallest bucket that merges it, or states that none does.
- To keep a deliberate step, stamp `Weight` or `MaxExtend 0` on its floor and ceiling panels with SolverProperties.
- A negative or nonfinite value, a value together with an `_alignment_` text, or a method other than RoomSkins keeps the original with a warning.

## Rules

- Only flat floors and ceilings with upright walls move. Each has its own target, so equal room heights are not needed.
- A group is every level of a connected block of rooms reached in steps no larger than the bucket. It moves as a whole or not at all, so two unstamped levels closer than the bucket never end up further apart.
- The target is the shared slab or other fixed level. Otherwise it is the level with most area among rooms on a shared slab, then the level with most area, then the lowest.
- Shared slabs, pitched roofs, ramps, leaning walls and steps inside a room stay fixed.
- A group is refused if it holds two fixed levels or two levels of one room, if any movement exceeds the bucket or MaxExtend (default 0.4 m), if a moving room has a Weight stamp on an affected panel, or if a room would lose its height, two rooms their shared wall, or a void between a ceiling and the floor above would close. If a room would move at both ends, both groups are accepted or neither.
- After the rebuild every room must be closed, match one original room and have the expected height and volume. Shared pairs, shared wall length in plan, slab areas and heights, and outside floor and roof areas by type must be unchanged. Otherwise the whole original result is kept.

## Design

- `LevelGroups.cs` holds the grouping, without geometry. `LevelAlignment.cs` reads and moves the room shells before OCCT splits shared faces. `StoreyAlignment.cs` keeps the replay and room checks. The axis comes from the room recovery (`BuildingUp`), so one ramp cannot tilt it. The explicit text modes keep `ResolveUp` and their behaviour.
- `LevelFrame.GroupFrames` is not reused and not changed. It compares each level only with the largest one. In the forced managed Tower solve at 0.21 it moved the level at 0.343 m to 0.040 m and left the next level at 0.443 m (above the lowest input point), so a 0.100 m difference became 0.403 m. It also groups frames already merged in a fixed 0.15 m band. A unit test records the difference.
- No new thresholds. Heights compare within the existing 1e-6 m. No changes to Clean3D, Extend3D, Solve3D, global tolerances or the native library. The component GUID and the existing inputs, their order and their defaults are unchanged.

## Results

Library runs on fresh copies in Release. Each Tower case has 31 closed rooms and the same 23 wall and 10 slab pairs as the original.

| Bucket (m) | Tower | TowerTilted |
| --- | --- | --- |
| 0 | Original, 11 lower levels | Same |
| 0.1, 0.22, 0.3626 | Original kept, 0.362691 m reported | Same |
| 0.362691, 0.363, 0.37 | One lower level, local 0 and 3.010 m, +29.61293 m³ | Same, +29.61286 m³ |
| 0.37, reversed and shuffled | Same as 0.37 | Same as 0.37 |
| 5 | Original kept | Not run |

- Nineteen of 21 lower rooms move, at most 362.691 mm. No step across a shared wall grows and the ten upper rooms keep their levels.
- Tower rounded to 0.1 mm and 1 mm gives the same decisions (+29.61268 and +29.61274 m³).
- Face3D Home uses the Standard method and is unchanged. The warning states that RoomSkins is required.

## Limits

- The setting does not detect intent. A deliberate step smaller than the bucket is merged and reported unless it is stamped.
- Steps larger than the bucket remain, but their size can change because each side may align to its own level.
- A merge that would change ground contact is refused with the whole result kept. A ground floor drifting around z = 0 m is therefore not aligned. A separate owner decision is needed to allow it.
- Input stamped throughout with Weight, for example Clean3D output, stays as drawn.
- One courtyard case (four rooms round a void) was checked with a local probe only and merged correctly.
- Not run for this version: Rhino or Grasshopper canvas solves, saved Grasshopper files and any thermal check.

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

- New: `LevelGroupsTests` (unit) and `RoomLevelBucketIntegrationTests` (39 native cases, added to the inventory). They replace the earlier movement tests that expected partial alignment and refusals by numeric pattern. `RoomWorkflowTests` and `SolveRoomsTests` cover invalid values, conflicts and the input's position, name and default.
- Local results on the tested content: 2,519 unit and 71 Grasshopper tests passed. Native: 972 results, 951 passed, 14 known failures, 7 known non-executions. The baseline comparison matches with no edits. Eight known failures report different values from the stored messages, the same eight as before this change. The native suite ran as ten separate filtered processes.
- Machine-local probe programs and logs are in `bucket-evidence` in the shared notes folder of the work sessions and are outside Git. The repository tests repeat the Tower, precision, shape and refusal cases.
- Hosted checks have not run on this content. The earlier hosted runs on #121 tested the replaced version.
- Next step: owner decision to push to draft #121, then hosted checks and an independent review before any merge.
