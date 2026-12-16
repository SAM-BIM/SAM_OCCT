# SolveRooms and workflow selection · Q4

[Draft PR #107](https://github.com/SAM-BIM/SAM_OCCT/pull/107) targets sow/2026-Q4 after #105 and #106, base 4b8c61b. Tested code 2903ed0d3bf071a4a661b5f12726095a6b1637ea (review fix of the opt-in gap closing; the gap-closing code 18edfec13a819c03f1fe1954609ee578f64a9742, the review revision 1dd3160c3fc016d0558efcfcd3c20c3cf328578f and the original code 5819079ae0d81e31ce39073a2ffbae5e33006771 are recorded below). See the PR for the final documentation head and hosted checks.

## Grasshopper

Supply one building per branch in metres to SAMOCCT.SolveRooms 1.1.1. Connect the original panels or the Panels output from ReviewRoomSkinGaps. Run defaults to false. Gap changes need explicit review in ReviewRoomSkinGaps or the guarded opt-in _closeGaps_. Never feed solved output back into the input. Existing Solve3D, AutoTuneSolver and ReviewRoomSkinGaps ports and defaults are unchanged.

| Input | Meaning |
| --- | --- |
| _panels | Unique polygonal boundaries. Separate shades and transfer windows independently. Keep intentional expansion joints apart before solving. |
| _run | True to solve. False clears output. |
| _workflow_ | Integer from the table below. Start with 0. |
| _expectedRooms_ | Zero skips the count check. A positive design count blocks any mismatch. Count rooms independently of the input file name. |
| _closeGaps_ | Optional, default False. True applies every trial that ReviewRoomSkinGaps would offer as a bucket stamp on panel copies and solves again with the resolved workflow. A passing result is replaced only at the same room count with more shared walls. A failed solve is replaced if the trial solve passes. Refused inputs and incomplete screens are never retried. Only counts are compared: room identity, volumes and joint intent are not verified. Check-only gaps stay open. Saved 1.0.0 definitions keep four inputs and behave as before. |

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

## Review fix at 2903ed0 · 16 December 2026

Status: draft, awaiting independent review. An independent review of 4605b27 (code 18edfec) found four issues. All are fixed in 2903ed0.

1. **A trial could cure a refusal.** Auto refuses the native fixture below as an ambiguous preparation stage. With _closeGaps_ the trial completed its solver stamps, and the retry re-routed to RoomSkins. It published 2 rooms and 1 shared wall across a deliberate 0.5312 m joint. Fix: RoomWorkflow.Route checks the input and selects the method once, from the original panels. Only a routed input is retried, tracked by explicit state, not message text. A refusal keeps its failure and reports "Gap closing not attempted". A routed geometric failure can still be replaced by a passing retry, under the same safeguards.
2. **Wording.** Diagnostics said "rooms unchanged" and "Rooms pass only with these gaps closed". Now they say "Applied N bucket trial(s) up to X m on panel copies". "Room count compared: N before and after" appears only when both runs passed. Otherwise they say "No passing original to compare". Every accepted retry adds "Room identity, volumes, topology and joint intent were not verified" and the joint and shaft warning. Tooltips and XML documentation match. SolveRooms is now 1.1.1, a description change: ports, GUID, order and defaults are unchanged.
3. **Provenance.** The retry re-ran Auto routing on stamped copies and could report Auto as "Selected by user". Now Retry reuses the resolved method with the original routing flags, Auto reason and fallback warnings. It does no re-routing and takes no further fallback. Standard keeps its reverse check. Stamped Prepared keeps its shared-boundary guard. A Construction result that fell back to Snapped retries Snapped. Manual Prepared is unchanged. When the retry loses, the original result and its explanation stay.
4. **Screening scope.** "Gap closing: no gaps found" was also reported for skipped, truncated and too-small scans. RoomSkinGapReview now exposes Complete and ScreeningMessage. An incomplete screen reports its scope and reason and applies nothing. A complete scan with no candidates says so. Strict approvals stay atomic.

Reproduction, committed as native tests in DeclaredPanelRecoveryTests:

- JointedSkins concatenates Skins(0,4) and Skins(4.5312,8) as generic Floor and Wall panels. All carry Weight and MaxExtend 1.0. All but the opposing walls 5 and 10 carry BucketSize 0.05 m. The ambiguous variant adds PhysicalThickness 0.2 m to panel 0.
- At 4605b27, 3 of the 4 new tests failed (evidence/before-Integration.test). With expected 0 and 2, Auto with closing published RoomSkins with 2 rooms and 1 shared wall. The control reported "Selected by user.". The mixed review test already passed.
- At 2903ed0 all pass. Explicit RoomSkins gives 2 rooms and 0 shared walls, and one supported trial exists. Both Auto runs keep the refusal, and the source panels are unchanged.
- The control has no thickness. It shows the limit of a count check: 2 rooms before and after, shared walls 0 to 1, total volume 67.2192 to 72 m³. The trial is accepted with the warning. _closeGaps_ therefore stays opt-in.
- Mixed case: the probe's extra rooms plus a third overlapping wall. Lenient closing applies one trial and refuses one. Strict approval of both keys applies none.

Local checks at 2903ed0, Windows Release. APPDATA pointed to a fresh scratch folder outside the repository. SAM_OCCT_SKIP_NATIVE_BUILD was true, with the staged SAM and SAM_Solver builds and the ABI v5 runtime in `build`. Run from the repository root:

~~~powershell
foreach ($suite in 'Unit','Grasshopper','Integration') {
    $project = "Testing/SAM.OCCT." + $suite + "Tests"
    dotnet build $project -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
    if ($LASTEXITCODE) { throw "Build failed $suite" }
    $extra = @()
    if ($suite -eq 'Integration') {
        $extra = @('--filter','FullyQualifiedName~DeclaredPanelRecoveryTests|FullyQualifiedName~RecoveryGroundAndReportIntegrationTests')
    }
    dotnet test $project --no-build -c Release -m:1 @extra
    if ($LASTEXITCODE) { throw "Tests failed $suite" }
}
~~~

Results, all with zero skips:

| Suite | Passed | New |
| --- | --- | --- |
| Unit | 1,716 | 19 |
| Grasshopper | 67 | 1 |
| Focused integration | 46 | 3 native, 1 managed |

The trx shows the new native cases ran and passed.

The new and updated tests cover:

- refusals: ambiguous, Declared, Air and thin Snapped;
- the stamp reclassification;
- the Standard fallback, accepted and order-sensitive;
- stamped Prepared, accepted and guarded;
- the Construction to Snapped retry, accepted and rejected;
- manual Prepared;
- incomplete, invalid and complete-empty screens;
- every scan exit;
- the GH refusal with _closeGaps_ True on version 1.1.1.

Rhino 9.1.26315 replay at 2903ed0:

- **Isolation.** Grasshopper loads the installed SAM through SAM.ghlink, still 18edfec from the earlier owner deployment. Nothing installed was changed. The script opens the original V7 definition directly, without the launcher, and never saves it. It swaps the two SAM_OCCT components for instances from a private copy of the 2903ed0 build in a separate AssemblyLoadContext. Their saved state is restored, including the four SolveRooms inputs.
- **Assembly proof.** The log records path, MVID and SHA256 for SolveRooms, ReviewRoomSkinGaps, the RoomWorkflow type and all five SAM_OCCT libraries, plus the SAM.Occt.Native and TK modules. All came from the private copy, with hashes equal to the 2903ed0 build. SAM and SAM_Solver are the installed copies, byte-identical to the staged test dependencies. The definition's hash and its folder were unchanged afterwards.
- **Controls.** Tas off, Auto, expected 0 and Apply approved off throughout.
- **Closing off**, with the saved four inputs: 38 of 38 rows equal Results.csv in method, rooms, shared walls (blanks included) and pass status.
- **Closing on**, with _closeGaps_ added through the variable input and wired True:
  - 5, 6 and 32 keep 31 RoomSkins rooms, with the Auto reason and shared walls 22 to 23.
  - 34 keeps Standard and 44 rooms with "Kept the original result": the 0.187 m trial added no wall.
  - 17 and 37 report the 0.531 m trial left open.
  - 13 keeps its failure.
  - The other 35 rows match closing off in method, counts, status and cluster panel summary.
  - 15, 16, 18 and 20 report "Gap closing not attempted" for refused inputs.
  - Softhouse 21, 22, 26 and 27 now report incomplete screens (1 or 4 skipped panels) instead of "no gaps found".

Evidence is machine-local in SAM-BIM/.review107-fix and is not committed. README.md indexes it. evidence/ holds the before and final test logs and trx files, and rhino/out/20261216-222338 holds the 76 rows, comparison and assembly log. Copy it with the V7 selector assets and the staged runtime when moving machines. A run of the uncommitted tree gave the same 76 results. It was superseded because the builds are not byte-deterministic.

Limits and risks:

- The count guard accepted the deliberate joint in the control. Geometry cannot tell a missing partition from a joint, so inspect every applied trial.
- The Rhino replay compared counts and panel summaries, not volumes. The native tests compare volumes.
- The full native suite, Tas and deployment were not run. %APPDATA%\SAM still holds 18edfec.

Next: an independent GPT-6 review of 2903ed0. Keep the PR in draft. Merge only after review, green hosted checks at the final head and owner approval.

## Opt-in gap closing at 18edfec · 16 December 2026

Superseded in part by the review fix above: retry method, wording and screening reports changed at 2903ed0.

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
