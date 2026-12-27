# SolveRooms 1.3.1 · maximum movement

[Draft #121](https://github.com/SAM-BIM/SAM_OCCT/pull/121) into `sow/2026-Q4` at `2cafef0`. Tested content `8bb0b5fc6689883d7388ab7b72d732f0bd1c9055`. Independent review and owner decision pending.

## Use

On one building branch, solve with Auto or RoomSkins first. Use the Grasshopper plus control after `_closeGaps_` to expose `_alignment_` and then `_maxMovement_`. Leave the text empty. Supply one number in metres. Only use this option when the rooms between slab supports should share one lower storey. Inspect Diagnostics for the selected count (includes fixed anchors), movement and volume change. Check the levels and excluded panels before simulation.

An absent, unwired or zero numeric input keeps the original workflow including [explicit requests](Room-Alignment-Q4.md). A negative or nonfinite limit, conflicting inputs, unsupported geometry or failed check keeps the baseline with a warning. Successful describes the published cluster. It can be true after rollback. GUID, default five inputs, outputs, text syntax, gap trials and partition limits are unchanged.

## Selection and limits

- RoomAlignment.cs retains the original SolveAligned signature and adds an overload. SAMOCCTSolveRooms.cs passes the number to it. RecoverRoomSkins.cs and RecoverPolygonalSkins.cs pass their existing wall and slab pair schedule into StoreyAlignment.cs before face splitting.
- InferStorey.cs uses local up and the lowest recovered floor and shared slab. At least two distinct lower rooms must support that same interval. Every lower room must have one flat cap at each end and the same original clear height. Use the source skins because pairing moves anchor ceilings to the slab centre.
- Every run must retain a wall path to a slab support after removing any one room. This excludes spurs and groups supported through a single junction. The test uses all lower rooms before applying the distance limit.
- Each connected run between anchors requires at least three distinct nonzero offsets with unequal successive spacings. A whole-millimetre floor offset from the datum or a nonzero whole-millimetre step to a neighbour within 1 µm is a conservative veto. This is a metric modelling assumption. Rounded noisy models can be refused. An intentionally irregular off-grid sequence with identical room heights and supports can still pass. No design-level identifier was available. Review this assumption independently before merge.
- Both ends are tested directly against the fixed targets. No chained snapping. The existing storey rebuild checks actual vertex travel, source reach and weights, pitches, possible crossings, closure, room correspondence, scaled volumes, exposure and shared boundaries. Shared slabs and upper rooms stay fixed. Only the lowest band is considered. No changes to Clean3D, Extend3D, global tolerances or the native kernel.

## Copied examples in Rhino 9.1.26315.13001

| Limit (m) | Selected / 21 | Moved | Floor / ceiling levels | Max travel (mm) | Volume change Tower / TowerTilted (m³) |
| --- | ---: | ---: | ---: | ---: | ---: |
| 0 | Off | 0 | 11 / 11 | 0 | 0 / 0 |
| 0.220 | 17 | 15 | 5 / 5 | 219.266 | +23.16024 / +23.16014 |
| 0.370 | 21 | 19 | 1 / 1 | 362.691 | +29.61293 / +29.61286 |

Full alignment gives local 0 and 3.010 m. The 19 moved locations are intentional. The ten upper rooms retained their bounds, volumes and locations. At partial alignment the four unselected lower rooms kept bounds and locations. Their measured volume differences were at most 0.000014 m³, within the existing relative tolerance.

All 20 GH solves had 31 closed shells, a bijection against independent interior points and exactly the scheduled 23 wall and 10 slab pairs. Panels went from 217 to 215 at full alignment. The only faces below 0.02 m² were the same two 0.013833 m² roof strips. Narrow exterior wall returns already existed in the original plan. A separate C# replay compared each room's projected vertex sets both ways (maximum difference below 1e-9 m), including reversed, shuffled (seed 47) and gap-trial runs. No new plan cuts or small rooms observed.

Use fresh copies of Tower.gh and TowerTilted.gh with sibling *-S02cavity-panel-input.sam in the same folder. The aligned demonstrations are comparison only. The harness opened each original five-input copy, restored the component into a private assembly context and reconnected saved wires. It saved and reopened six-input Storey and seven-input slider copies, checked the saved sources before swapping, and solved again. It also checked unwired, zero, negative, conflicting and text-only requests. No alignment helper or installed add-in changes. The host supplied matching SAM dependencies. SHA256 matched all seven loaded OCCT assemblies including the native bridge and five checked host dependencies. Original file hashes were unchanged.

Machine-local evidence under SAM-BIM/mv/final includes rhino.py, RoomsLoader.dll, rhino.log, probe/Program.cs, probe/check.py, probe/xy.py, probe/summary.txt and probe/xy.log. Provision these separately with the examples and reference-tower.json and reference-tilted.json from the rev9 validation runs folder. These assets are outside Git. No thermal validation.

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

- RoomWorkflowTests, SolveRoomsTests and DeclaredPanelRecoveryTests cover input conflicts, port identity, both endpoints, ordering, tilted and translated rooms, pitched upper roof retention, lower pitch refusal, steps inside the limit, source constraints and rollback. Added 16 native IDs to native-test-inventory.txt. No baseline edits.
- Local passes on tested content include 2,505 unit, 71 Grasshopper and 51 native tests filtered by `FullyQualifiedName~RoomAlignment`. The full local comparison combined 13 earlier groups with the affected group rerun after adding the neighbouring-step guard. 949 results, 928 passed, 14 known failures and 7 expected non-executions. Eight known failure messages differed from the stored signatures. No unexpected outcome. See mv/final/summary.md.
- [Hosted native](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52003251832), build and SPDX passed on the tested content. See the PR for the subsequent record-only head. Next step is independent review of split-level selection and rollback before any owner merge decision.
