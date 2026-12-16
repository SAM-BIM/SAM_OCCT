# SolveRooms and workflow selection · Q4

[Draft PR #107](https://github.com/SAM-BIM/SAM_OCCT/pull/107) targets sow/2026-Q4 after #105 and #106, base 4b8c61b. Tested code 5819079ae0d81e31ce39073a2ffbae5e33006771. See the PR for the final documentation head and hosted checks.

## Grasshopper

Supply one building per branch in metres to SAMOCCT.SolveRooms 1.0.0. Connect the original panels or the Panels output from ReviewRoomSkinGaps. Run defaults to false. Gap changes still need explicit review. Never feed solved output back into the input. Existing Solve3D, AutoTuneSolver and ReviewRoomSkinGaps ports and defaults are unchanged.

| Input | Meaning |
| --- | --- |
| _panels | Unique polygonal boundaries. Separate shades and transfer windows independently. Keep intentional expansion joints apart before solving. |
| _run | True to solve. False clears output. |
| _workflow_ | Integer from the table below. Start with 0. |
| _expectedRooms_ | Zero skips the count check. A positive design count blocks any mismatch. Count rooms independently of the input file name. |

Read Workflow and Diagnostics first. RoomCount includes rejected candidates. Successful means geometry checks passed. Only then are AdjacencyCluster and SharedWalls (wall panels with two owners) published. Review small cells, omitted panels, unusual adjacency, space identity, site ground and constructions before simulation.

| Value | Method | Use |
| --- | --- | --- |
| 0 | Auto | Reads source declarations first, then complete solver settings on generic walls and floors, then physical thickness. Otherwise checks room skins. Mixed or unsupported evidence can stop the run. |
| 1 | RoomSkins | Separate closed rooms. Default joining distances are 0.50 m for walls and 0.15 m for slabs unless overridden. Narrow intentional gaps can resemble partitions. |
| 2 | Standard | Partition networks. Uses Solve3D with 0.21 m between levels and the verified resolved cells directly. |
| 3 | Prepared | Already extended boundaries, including prepared internal loops or Air. Uses 0.01 m sewing with coverage checks. |
| 4 | Construction | Physical element panels with thickness. Snap junctions at 0.30 m, clean and extend with a 0.50 m margin, then build as prepared. |
| 5 | Declared | SurfacePosition evidence. Missing or incompatible declarations are refused. |
| 6 | Snapped | Same as 4 with the junction snap omitted. Use when the input has already been snapped. |

## Decisions and limits

- RoomWorkflow.cs selects routes using input properties. No file names, room targets or example IDs enter selection. RecoverRoomSkins and RecoverDeclaredPanels expose missing edge support through typed diagnostics and reuse the interior point correction. In Auto only, unsupported edges without local buckets allow Standard. Failed opposite-skin checks, ambiguous matches and count mismatches never trigger a search for a higher count. Construction can retry once without snapping on an open shell.
- Reject zero rooms, open shells, invalid volume, non-interior or multiply owned locations and panels without one or two owners. The sorted bounding-box sweep limits active comparisons to one million per validation. This checks point ownership, not arbitrary shell overlap or complete equivalence of topology. A minimum volume below 0.1 m³ warns without deleting geometry. Air panel count checks cannot establish per-face provenance.
- For Standard up to 500 input panels also validate reversed input and compare room count, shared wall count and sorted volumes. Above 500 skip the second solve with a warning. This limit bounds added work, not the underlying native solve. Other routes lack this automatic reverse check. Geometry alone cannot identify intentional cavities or decide whether a prepared or snapped stage was supplied.

## Local validation on 16 December 2026

Windows Release with sibling SAM and SAM_Solver build assemblies and ABI v5 native bridge. Redirect APPDATA before any build. With the bridge staged set SAM_OCCT_SKIP_NATIVE_BUILD=true. Run from the repository root.

~~~powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false --filter "FullyQualifiedName~DeclaredPanelRecoveryTests|FullyQualifiedName~RecoveryGroundAndReportIntegrationTests"
~~~

Passed 1,672 unit, 66 Grasshopper and 42 focused integration tests, zero skips. RoomWorkflowTests, SolveRoomsTests and DeclaredPanelRecoveryTests cover input refusal, port order, disabled output, declarations, expected counts and separated rooms. An earlier stalled GH test host was stopped and two complete runs passed. The full native suite was not repeated. The #105 comparison recorded 20 existing failures and two skips.

Machine-local V6 selector under SAM-BIM/.gh9-home-check/SAM-Selector-105/20261215-212205/Tas-v6-Rooms. Launch Open v6 in Rhino 9.cmd in a fresh session. The initial incomplete private runtime was missing native dependencies. The corrected run trials-verify-20261216-154817.txt used adjacent OCCT dependencies. Results.csv compares the Rhino run with the console replay in SAM-BIM/.gap-review/v6/run.txt. These assets, model files and runtime must be provisioned separately. Reproduce with the selector on Auto, expected count zero, Apply approved off and Tas off. Console and Rhino used the same executable logic before whitespace and unused test import cleanup. No production deployment or simulation.

- 38 selector entries including controls and trial variants. Both runs agreed on method, count, pass status and published shared wall counts. 27 released, 11 withheld. The five original cases gave 3/3/2/31/31 rooms. Local gap controls kept 31 rooms and went from 22 to 23 shared walls.
- All ten Softhouse stage variants passed geometry checks. Openings alone gave 56, other stages 59. Forward and reverse extraction gave 156 and 155 shared walls respectively. A 0.01239 m³ cell required a new interior point. Review both differences before accepting design topology.
- Revit Home returned 7 versus 6 reversed and was withheld. Face3D Home produced 20 with an open shell. The 1,320-panel case stopped on a boundary count mismatch after about 8.4 s locally. No scaling guarantee follows from one large case.
- Other holds include duplicate IDs, apertures, incompatible skins and local trials. Extra controls in .gap-review/v6/controls.txt showed Standard gives 44 rooms for Test2 where Auto refuses an unmatched opposite skin. Expected 8 blocked a 9-room result. Expected 31 blocked the original 32-room tower including the cavity and accepted the corrected tower.

Next independently review the routing assumptions, retained openings and refusal paths. Trace the first differing Revit Home partition and compare Softhouse shared boundaries by location before considering broader automatic repair. Keep the PR in draft pending review.
