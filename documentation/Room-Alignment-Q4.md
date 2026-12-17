# SolveRooms 1.2.0 · approved elevations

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
