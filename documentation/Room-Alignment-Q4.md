# SolveRooms 1.3.0 · approved storey levels

[Draft #108](https://github.com/SAM-BIM/SAM_OCCT/pull/108), tested code e2830e707465d58e0edeb93f1b17708c77ead99c. The new Storey request below is separate from the original Roof and Floor requests. The existing optional input, component GUID, names, order and default behaviour are unchanged.

## Storey alignment

The owner selected all 21 lower rooms including the two beneath the towers. The example uses those two rooms as anchors, holding the shared slabs and the ten upper rooms fixed. No fixture names, counts or datums control the production solver.

On a passing RoomSkins result, enter `Storey` in `_alignment_` to inspect recovered floor and ceiling offsets in Diagnostics. The original result is kept. Then specify one line in metres, using invariant decimals.

`Storey count maxMove targetFloor targetCeiling sourceFloor:sourceCeiling ...`

All offsets are measured along the building up direction from the lowest recovered point. Count is the number of selected rooms, distinct from Expected rooms for the whole model. Every listed pair must exist and each matching room is included. Only list pairs approved together. A range alone never selects a room. An intentional split with the same pair as a selected room cannot be distinguished by this command. Do not approve the pair in that case. Use Off or blank to restore the baseline. Verify **Aligned Storey** in Diagnostics. A warning with **Skipped alignment** keeps the original cluster, so Successful alone does not confirm the change.

Example used for models 3 and 4 in the machine-local Rooms v9 selector and for the independent repository regression with an additional cavity.

```text
Storey 21 0.37 0 3.01 0:3.01 0.128156:3.098156 0.144305:3.114305 0.166755:3.136755 0.177728:3.147728 0.199650:3.169650 0.219266:3.189266 0.225801:3.195801 0.226334:3.196334 0.262751:3.232751 0.362691:3.332691
```

The permit is relative to the recovered geometry and applies to any branch matching these pairs. Clear it before switching to unrelated models. A 370 mm travel limit was chosen for this approved case only. The existing 50 mm veto for single-cap requests is unchanged.

## Method and limits

RoomAlignment delegates the new mode to StoreyAlignment. It replays the accepted panels, including accepted trial gap settings, through RecoverRoomSkinsCore. The box and polygonal paths adjust fresh shells after pairing the room skins, before FinishRooms splits shared faces. This avoids treating every split wall edge as an independent source. Up comes from the existing floor normal convention. Selected rooms require flat caps and straight walls parallel to up. The correction translates cap endpoints only along that axis. A pitched or stepped selected room, conflicting weight, insufficient source reach, possible storey crossing or failed validation cancels the entire operation. The most restrictive reach on each moving room governs its additional travel. Outlines without closed source skins and Standard, including Face3D Home, do not support this request.

Normal native reconstruction and room validation still apply. The comparison uses interior point correspondence, expected intervals and volume scaling, shared owner pairs, aggregate shared wall lengths, slab heights and areas, and exposed cap areas by type. The check is conservative and does not establish architectural intent. Panel IDs and wall segmentation may change on reconstruction. Review existing excluded panels separately. No global bucket change or modification to Clean3D or Extend3D.

## Storey validation

Windows Release with isolated assemblies and ABI v5 passed 1,733 unit, 68 Grasshopper and 94 focused native tests with no skips. Use the Release commands below with `|FullyQualifiedName~SharedVertex` appended to the filter. Thirteen additional native cases are in the inventory. No baseline entries changed. See [final checks](https://github.com/SAM-BIM/SAM_OCCT/pull/108/checks) and the PR description for the hosted comparison.

| Input | Rooms | Shared walls / slabs | Lower floor / ceiling along up, m | Volume change, m³ |
| --- | ---: | ---: | ---: | ---: |
| Tower | 31 | 23 / 10 | 12.240000 / 15.250000 | +29.61293 |
| Tilted Tower | 31 | 23 / 10 | 8.197334 / 11.207334 | +29.61286 |
| Repository whole-level-towers | 32 | 26 / 10 | 12.240000 / 15.250000 | +29.53307 |

Original, reversed, shuffled (seed 47) and gap-closing runs retained these counts and closed shells. The repository fixture keeps its extra cell. Tests also cover a separate 250 mm split, a pitched roof with explicitly matched bounds, ground, reach and ambiguous requests.

Rhino 9 v9 run 20261217-174241 measured zero floor and ceiling spread to eight decimal places across the 21 lower rooms of each selector tower. Maximum travel 362.691 mm. The panel total changed from 217 to 215 as two exterior wall pieces disappeared. Off restored the original counts. Pitched L-shape, split levels and Home refused the tower request. Model 38 still accepted the single-roof example. Loaded solver, GH and native hashes matched the isolated build. The volumes above are direct solver readings. Rhino volume readback was unavailable. Tas was off. Local selector and logs are outside Git.

## Earlier single-cap work

[Draft #108](https://github.com/SAM-BIM/SAM_OCCT/pull/108) against sow/2026-Q4, base 0090ff5. Tested code bc4d9ea50559ba518b053caa5b3bacb127923507. See [independent review and final validation](Shared-Vertex-Repair-Q4.md#independent-review-and-correction).

## Use

Run SolveRooms normally and check the resolved method, expected rooms, shared boundaries and gaps. On RoomSkins, add the voluntary string input `_alignment_` after `_closeGaps_`. Leave blank to preserve the original result. Enter one line per building branch in metres using decimal points.

- `Roof 13 13 13.008` approves every roof at 13 and 13.008 m on that branch for a 13 m target.
- `Floor 10 10 10.03` approves the corresponding lower caps for 10 m.

The first number is the target. List the exact source elevations including any stationary anchor. Only use this where all matching panels belong together. If another intentional step shares the same role and height, leave alignment off. Do not separate connected rooms just to select a subset. Successful describes the published cluster. Check Diagnostics for **Aligned** with source IDs and movements or **Skipped alignment** with the reason for retaining the original.

## Engineering decision

No reliable common design datum was found in the RoomSkins contract. SurfacePosition describes boundary placement and routes separately. SolverProperties provide movement settings. Clean3D SnapStage, NormalizeCaps, LevelFrame.Cluster, GroupFrames, LevelGroup and ExpectedSpaceSet group geometric evidence. Neither a frame band nor chained ClusteredElevations proves intent. ReviewRoomSkinGaps approves opposing boundaries, a separate decision.

RoomWorkflow.SolveAligned retains Route, Execute and CloseTrialGaps, including the actual accepted trial copies. One fixed-method Retry runs on rebuilt panel copies with original IDs. Horizontal cap intersections with vertical edges keep XY fixed. Each cap edge requires one complete wall end. No chain clustering. The local 50 mm movement ceiling is a conservative scope choice, subject to tighter MaxExtend. Explicit weights on moved panels block alignment. Matching uses 1e-7 m. Review found that the same tolerance was added to the movement limits. At d9d6097 the largest incident endpoint displacement is checked with only 1e-12 m arithmetic allowance. For a 30 mm move, MaxExtend of 30 mm passes and 29.99995 mm retains the original result with a warning. The explicit heights select all matching caps, including stationary anchors. No height is inferred from proximity. The prism, ownership and rollback checks below remain necessary. Global tolerances are unchanged.

The ordinary recovery and Validate checks still apply. The extra comparison requires a bijection by original interior point, single matching top and bottom polygons per room, unchanged XY loops and cap types, approved Z intervals only, and shell volume within one part per million of footprint times height. It compares shared owner pairs, aggregate shared wall length and slab area. The selected rooms must connect by shared walls. Potential crossings of another room's opposite cap are refused. This bounds new overlap for vertical prisms assuming a valid baseline. It cannot certify arbitrary baseline solids or infer external design intent.

Unsupported cases include intermediate slab movement, multiple distinct groups per solve, mismatched source outlines, split caps, tilted or pitched geometry, holes, openings and ambiguous support. Partial wall contact can cause conservative rejection. Gap recovery can already correct open outlines, so inspect measured output first. This change does not add constructions, glazing, loads or weather.

## Evidence

Release on Windows, staged sibling SAM and SAM_Solver, ABI v5 runtime in build. Use a fresh process APPDATA outside the checkout before any build.

```powershell
$env:APPDATA = (New-Item -ItemType Directory (Join-Path $env:TEMP ([guid]::NewGuid()))).FullName
$env:SAM_OCCT_SKIP_NATIVE_BUILD = 'true'
foreach ($suite in 'Unit','Grasshopper','Integration') {
    $project = "Testing/SAM.OCCT.$($suite)Tests"
    dotnet build $project -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
    if ($LASTEXITCODE) { throw 'Build failed' }
    $extra = @()
    if ($suite -eq 'Integration') {
        $extra = @('--filter','FullyQualifiedName~DeclaredPanelRecoveryTests|FullyQualifiedName~RecoveryGroundAndReportIntegrationTests|FullyQualifiedName~ControlledWorkflowLevelGroupIntegrationTests|FullyQualifiedName~RoomAlignment')
    }
    dotnet test $project --no-build -c Release -m:1 @extra
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
```

Unit 1716 → 1718, Grasshopper 67 → 68, focused native 51 → 71. Zero failures or skips. Additional 27 passed across StackedSlabInterface, AdjacencyClusterShellFaceFilter, ShellsBoolean, ShellsFromVerticalFace3Ds and ShellsRepair. Build warnings include MSB3277 and CS7035. Full native suite outstanding.

| Second cap in two-room fixture | Before m³ total | After m³ total |
| --- | ---: | ---: |
| Roof 13.008 → 13 | 72.0936 | 72 |
| Roof 13.030 → 13 | 72.3510 | 72 |
| Floor 10.008 → 10 | 71.9064 | 72 |
| Floor 10.030 → 10 | 71.6490 | 72 |

Native tests in DeclaredPanelRecoveryTests check the above volumes, closed shells and a 9 m² wall shared by the same two rooms. Roof cases cover both gap modes. Additional coverage includes stacking, concavity, an oblique plan, slopes, chained heights, reversal, shuffling, ground and limits. RoomWorkflowTests and SolveRoomsTests cover refusal and port compatibility.

Machine-local evidence in SAM-BIM/.levels108. Copy separately for reproduction. run.ps1, evidence/final-* and rhino/check.py use the #107 V7 harness with private assemblies. Rhino 9 run 20261216-231202 matched 76/76 reference rows on method, counts, success, Tas off and geometry summary, including panel types and owners. Saved four inputs restored, fifth inserted and wired. No separate saved five-port file roundtrip. Verified loaded managed solver, GH component and native SHA256 against staged files. Volume unavailable from the replay helper. Whole GH solution times for the 31-room tower were 1281/851 ms off/on. One unsupported tower target took 2165 ms including rollback. Single samples only. Twelve requests across six V7 models retained identical sorted face type, centroid Z, area and owner-count summaries. Shaft and split-level examples already recovered at 13 m.

Private geometry.py run 20261216-231611 exercised a positive GH request with the two-room fixture. Roofs at 13/13.008 became 13/13, areas 12.3/11.7 m² and shared wall 9 m² with two owners. Tas off. Geometry acceptance alone does not establish Tas readiness. Next review the grouping and rollback limits independently.
