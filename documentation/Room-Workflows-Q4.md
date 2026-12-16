# SolveRooms and workflow selection · Q4

[Draft PR #107](https://github.com/SAM-BIM/SAM_OCCT/pull/107) targets sow/2026-Q4 after #105 and #106, base 4b8c61b. Tested code 18edfec13a819c03f1fe1954609ee578f64a9742 (opt-in gap closing; the review revision 1dd3160c3fc016d0558efcfcd3c20c3cf328578f and the original code 5819079ae0d81e31ce39073a2ffbae5e33006771 are recorded below). See the PR for the final documentation head and hosted checks.

## Grasshopper

Supply one building per branch in metres to SAMOCCT.SolveRooms 1.1.0. Connect the original panels or the Panels output from ReviewRoomSkinGaps. Run defaults to false. Gap changes need explicit review in ReviewRoomSkinGaps or the guarded opt-in _closeGaps_. Never feed solved output back into the input. Existing Solve3D, AutoTuneSolver and ReviewRoomSkinGaps ports and defaults are unchanged.

| Input | Meaning |
| --- | --- |
| _panels | Unique polygonal boundaries. Separate shades and transfer windows independently. Keep intentional expansion joints apart before solving. |
| _run | True to solve. False clears output. |
| _workflow_ | Integer from the table below. Start with 0. |
| _expectedRooms_ | Zero skips the count check. A positive design count blocks any mismatch. Count rooms independently of the input file name. |
| _closeGaps_ | Optional, default False. True closes every trial gap that ReviewRoomSkinGaps would offer, on panel copies, and solves again. The closed result is kept only if it passes with the same rooms and more shared walls, or if only it passes. Check-only gaps stay open. Saved 1.0.0 definitions keep four inputs and behave as before. |

Read Workflow and Diagnostics first. RoomCount includes rejected candidates. Successful means geometry checks passed. Only then are AdjacencyCluster and SharedWalls (wall panels with two owners) published. Review small cells, omitted panels, unusual adjacency, space identity, site ground and constructions before simulation.

| Value | Method | Use |
| --- | --- | --- |
| 0 | Auto | Reads source declarations first, then complete solver settings on generic walls and floors (checked as room skins, then built as prepared), then physical thickness. Otherwise checks room skins. Mixed or unsupported evidence can stop the run. |
| 1 | RoomSkins | Separate closed rooms. Default joining distances are 0.50 m for walls and 0.15 m for slabs unless overridden. Narrow intentional gaps can resemble partitions. |
| 2 | Standard | Partition networks. Uses Solve3D with 0.21 m between levels and the verified resolved cells directly. |
| 3 | Prepared | Already extended boundaries, including prepared internal loops or Air. Uses 0.01 m sewing with coverage checks. |
| 4 | Construction | Physical element panels with thickness. Snap junctions at 0.30 m, clean and extend with a 0.50 m margin, then build as prepared. |
| 5 | Declared | SurfacePosition evidence. Missing or incompatible declarations are refused. |
| 6 | Snapped | Same as 4 with the junction snap omitted. Use when the input has already been snapped. |

## Decisions and limits

- RoomWorkflow.cs selects routes using input properties. No file names, room targets or example IDs enter selection. RecoverRoomSkins reports missing edge support through typed SkinDiagnostics; RecoverDeclaredPanels does not, so Declared never falls back. Both reuse the interior point correction. In Auto only, unsupported edges without local buckets allow Standard, and the room-skin refusal is kept as a warning.
- Complete solver settings (BucketSize, Weight, MaxExtend) do not prove extension. Clean3D, Extend3D and Solve3D outputs carry them, and SolverProperties stamps room-skin inputs with them. Auto therefore checks stamped wall and floor boundaries as room skins first and builds them as Prepared only when the skins refuse. Stamped input with Air or internal loops goes straight to Prepared. A stamped Prepared result whose rooms share no wall or slab is withheld, and a stamped Prepared failure says to choose Construction, Snapped or Standard for unextended boundaries. Manual Prepared is unchanged. Failed opposite-skin checks, ambiguous matches and count mismatches never trigger a search for a higher count. Construction can retry once without snapping on an open shell.
- Reject zero rooms, open shells, invalid volume, non-interior or multiply owned locations and panels without one or two owners. The sorted bounding-box sweep limits active comparisons to one million per validation. This checks point ownership, not arbitrary shell overlap or complete equivalence of topology. A minimum volume below 0.1 m³ warns without deleting geometry. Air panel count checks cannot establish per-face provenance.
- For Standard up to 500 input panels also validate reversed input and compare room count, shared wall count and sorted volumes. Above 500 skip the second solve with a warning. This limit bounds added work, not the underlying native solve. Other routes lack this automatic reverse check. Geometry alone cannot identify intentional cavities or decide whether a prepared or snapped stage was supplied.

## Opt-in gap closing at 18edfec · 16 December 2026

Owner request during V7 testing: close trial gaps without picking each one. Measured first. On the 38 selector models, applying every supported trial blindly gave models 5, 6 and 32 one more shared wall (22 to 23) but turned two-level-tilted from 44 passing rooms into no rooms. Its bucket stamp disables the Auto Standard fallback. Closing therefore needs an outcome guard.

- RoomSkinGapReview.CloseTrials applies every supported trial on panel copies, smallest gap first. A trial that shares a panel with a closer one or overlaps a third face stays open and is listed in RefusedTrials. Unsupported or incomplete input applies nothing. Scan and strict approvals are unchanged.
- RoomWorkflow.Solve(panels, method, expected, closeTrialGaps) solves as before, closes the trials, then solves again with the resolved method (the requested one if the first solve failed). It keeps the closed result only if it passes with the same room count and more shared walls, or if only it passes. Otherwise it keeps the original and gives the reason. Diagnostics list closed and refused gaps. Check-only gaps are never closed. Geometry cannot separate a missing partition from a deliberate joint, so a closed result still needs review.
- SolveRooms 1.1.0 adds optional _closeGaps_, default False, looked up by name. Saved 1.0.0 definitions keep four inputs and behave as before; add the input with the zoomable + or update the component.

Local checks at 18edfec (APPDATA redirected, SAM_OCCT_SKIP_NATIVE_BUILD=true, commands below): 1,697 unit (9 new), 66 Grasshopper and 42 focused integration tests passed, zero skips. Native console replay of the 38 selector models with the _rw-fix build:

| _closeGaps_ | Result |
| --- | --- |
| False | Method, rooms, shared walls and pass status identical to the 1dd3160 replay for all 38. |
| True | 5, 6 and 32: 31 rooms, shared walls 22 to 23, kept. Two-level-tilted: a 0.187 m trial added no shared wall, original 44 rooms kept. 17 and 37: the 0.531 m trial is refused because a third panel overlaps it. Other models unchanged. No regressions. |

Machine-local: the harness lives in the session scratchpad and is not committed. The Rhino V7 replay was not repeated for 18edfec. BuildAlls_v5 deployed 18edfec to %APPDATA%\SAM for owner testing.

## Review revision at 1dd3160 · 16 December 2026

Independent review found four issues. All were fixed in 1dd3160:

1. Auto sent any wall and floor input with complete solver settings to Prepared. SolverProperties room-skin inputs carry the same stamps.
2. SolveRooms used fixed port indices.
3. The routing, retry, reverse and ownership paths had no automated tests.
4. Test names did not follow Method_State_Expected.

Native solver calls now sit behind an internal RoomSolvers class. RoomWorkflowTests substitutes managed box-room clusters for them. The 16 new unit tests cover:

- every Auto route, including the stamped room-skin check;
- the zero-shared-boundary hold;
- the Standard fallback with and without local buckets;
- the single snap retry, with no retry on a count mismatch or a manual workflow;
- the reverse-order hold and the skip above 500 panels;
- ambiguous locations and panels without an owner.

Port names, order and defaults are unchanged.

Same environment and commands as below, with the dependency builds and native runtime copied from the V6 worktree, APPDATA redirected and SAM_OCCT_SKIP_NATIVE_BUILD=true. Passed 1,688 unit (16 new), 66 Grasshopper and 42 focused integration tests, zero skips.

The console replay of the same 38 entries and 8 controls on 1dd3160 matched run.txt and controls.txt in method, room count, shared walls and pass status for every case. The Softhouse A and B variants still go straight to Prepared because they contain openings. The panels_extended variants now record the room-skin refusal (missing edge support) before the same Prepared result.

A probe retyped six inputs to generic Wall and Floor and stamped them as SolverProperties would (BucketSize 0.50 m on walls and 0.15 m on slabs, Weight 1, MaxExtend 0.4). The harness is machine-local in the session scratchpad and is not committed.

- At f21b770 all six went to Prepared. Both towers were published with 31 rooms and 0 shared walls.
- At 1dd3160 Generic-LShape, Generic-NarrowShaft, Generic-SplitLevels and Input-Panels-Test1 return their room-skin results: 3/4, 3/2, 2/1 and 2/0 rooms/shared walls.
- At 1dd3160 both towers are withheld because their 31 rooms share no wall or slab.
- Why the retyped towers refuse room skins has not been investigated.

Rhino 9 replay at 1dd3160 (machine-local):

- Location: the V7 selector in SAM-BIM/.gh9-home-check/SAM-Selector-105/20261215-212205/Tas-v7-Rooms. It is a copy of V6 with the 1dd3160 SAM_OCCT assemblies in `rooms`; the native libraries are byte-identical to V6. Trials.py still wires SolveRooms by port position, which is valid because the port order is unchanged.
- Run: verify mode via verify.py in Rhino 9.1.26315, with Tas off. Log: trials-verify-20261216-162231.txt. Results.csv compares it with the 1dd3160 console replay.
- Result: all 38 entries matched the console in method, room count, published shared walls and pass status. 27 were released and 11 withheld, the same as V6.
- Manual tests: launch Open v7 in Rhino 9.cmd and follow Start here.md.
- Like V6, these assets and the runtime must be provisioned separately on another machine.

## Original validation at 5819079 · 16 December 2026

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

Next the owner tests V7 with _closeGaps_ on and decides whether it should stay default False. Then independently review the routing assumptions, retained openings and refusal paths. Trace the first differing Revit Home partition and compare Softhouse shared boundaries by location before considering broader automatic repair. Keep the PR in draft pending review.
