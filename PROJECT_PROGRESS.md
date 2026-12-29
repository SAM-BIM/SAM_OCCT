# Project Progress - SAM_OCCT (2026-Q4)

## Q4 release merged into master (SAM_OCCT#130) - 2026-12-29

- **PR/status:** [SAM_OCCT#130](https://github.com/SAM-BIM/SAM_OCCT/pull/130) merged into `master` at `18e09b4ebb39c7e11a81ce270bcab44d1aba06df` on 2026-12-29.
- **Work:** promoted `release/2026-Q4` (`f34a3133f9ba9c3fec715e2bb7e73c9dc17d7392`) into `master` with a merge commit. The merge tree equals the release tree; `master` keeps its own `CLAUDE.md`.
- **Decisions:** the release branch is `sow/2026-Q4` without the internal agent and continuity files; other internal-looking documentation is retained, and non-essential documentation housekeeping is deferred to Q1 (owner, 2026-12-29).
- **Validation:** push-to-`master` runs on the merge commit: [Build (Windows) success](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52547083863).
- **Remaining gaps:** Not done, as instructed: installer, tags, publication, deployment, quarter freeze, Q1 bootstrap. `sow/2026-Q4` and `release/2026-Q4` are kept.
- **Follow-up:** none for this merge. Installer, tags and publication remain a separate owner decision.

## Q4 closeout for [#128](https://github.com/SAM-BIM/SAM_OCCT/pull/128) (ValidateSpaces: flat rooms beside pitched roofs) · 2026-12-29

- **Status:** merged into `sow/2026-Q4`, merge SHA `fcc8441e41699f2435b1290fc33006c147ffe5cf`, final head `14b2ac0f5c8e427ecee290724d21683e46fb9e6c`; task branch deleted. Owner asked for review and merge.
- **Completed:** a sloped roof's plane offset is no longer read as a level height; nearly flat caps use their middle height. Sloped-room results unchanged. Fixes the mixed-roof item left open by #126 and #127.
- **Files:** `ExpectedSpaceSet.cs`, `SlopedSpanCheck.cs`, `SlopedSpanCheckTests.cs`, `ValidateSpacesSlopedRoofIntegrationTests.cs`, `native-test-inventory.txt`, `docs/Modeling-Guide.md`, the record.
- **Validation:** tested content `215c990` (later commits are docs only): local unit 2548, Grasshopper 88; native 1167 tests match baseline (14 known failures, 7 not run). GitHub build and SPDX passed at the final head; hosted native was still running at merge (not awaited, owner's rule). Commands: [record](documentation/ValidateSpaces-Sloped-Roof-Q4.md).
- **Open:** level heights are one list for the whole model, so a flat floor or ceiling elsewhere, at a height inside a room, can still cause a misreport. Not run inside Rhino. README `sow/2026-Q2` badge and submodule wording stale.
- **Next step:** read the hosted native result for #128, then check the components on a live Grasshopper canvas.

## Q4 closeout for [#127](https://github.com/SAM-BIM/SAM_OCCT/pull/127) (two entry points: docs and chain tests) · 2026-12-29

- **Status:** merged into `sow/2026-Q4`, merge SHA `7e330a6387640bc728c2236581085d18b3230102`, tested head `bb4096cadffc18c30c2efc181b8fea3dd249b1be`; task branch deleted. Owner approved the merge.
- **Completed:** README and Modeling Guide rebuilt around `SolveRooms` and `CreateAdjacencyClusterByShells`; room-skin gap note; Generic chain tests (23 native, 3 Grasshopper cases). No production code change. This completes the six-item component review plan.
- **Files:** `README.md`, `docs/Modeling-Guide.md`, `documentation/ReviewRoomSkinGaps.md`, `documentation/Two-Entry-Point-Docs-Q4.md`, the two new `GenericChain*Tests.cs`, `SAM.OCCT.GrasshopperTests.csproj`, `native-test-inventory.txt`.
- **Validation:** local unit 2544, Grasshopper 88, focused native 133 passed; GitHub build, SPDX and native passed at the tested head. Commands and prerequisites: [record](documentation/Two-Entry-Point-Docs-Q4.md).
- **Decisions / limits:** expected room points come from machine-local `reference.sam` files (not committed); sliver and split-wall cases are synthetic. CI does not run the Grasshopper tests; nothing checked on a live canvas.
- **Open:** `ValidateSpaces` can misreport a flat room in a mixed pitched and flat model; the README `sow/2026-Q2` badge and submodule wording are stale.
- **Next step:** check the components on a live Grasshopper canvas, then decide on the mixed-roof fix.

## Q4 closeout for [#126](https://github.com/SAM-BIM/SAM_OCCT/pull/126) (ValidateSpaces verifies sloped-roof rooms) · 2026-12-29

- **Status:** the owner asked in chat to merge if it passes, without waiting for the hosted native check. Merged into `sow/2026-Q4` at `3aabd277782f9fc64c96d5e1c80ac99a5d02d543` from head `7ce8643cdcb50c69764ce56d442fc1aa43c8c317` (tested content `4acd2d9`; later commits are record and test inventory only). Build and SPDX passed; no review comments on GitHub. The advisory [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52406736813) was still running at the merge. Remote branch deleted.
- **Work:** `ValidateSpaces` reported correct rooms under a pitched roof as `IncorrectlyBounded`. A room with a sloped roof or floor is now checked against `sourcePanels_` (new `SlopedSpanCheck.cs`); component 1.0.1 adds the `UnverifiedSpaces` output.
- **Behaviour change:** without `sourcePanels_`, a sloped room is `SpanNotVerifiable` and `Valid` is false. Flat rooms are checked as before.
- **Validation (session-reported, local):** 2,544 unit and 85 Grasshopper tests passed; 1,140 native tests match the baseline, composed from a full run and a 103-test rerun after supplying missing SAM resources. Details: [sloped roof record](documentation/ValidateSpaces-Sloped-Roof-Q4.md). Not run in Rhino.
- **Open:** a model mixing pitched and flat rooms can still report a flat room `IncorrectlyBounded`. The hosted native runs of #125 and #126 passed.
- **Next:** documentation (`docs/Modeling-Guide.md` and README describe the two entry points and the `sourcePanels_` requirement) and committed Generic chain tests.

## Q4 closeout for [#125](https://github.com/SAM-BIM/SAM_OCCT/pull/125) (component surface: Validate, ByShells diagnostics, ribbon exposure) · 2026-12-28

- **Status:** the owner asked in chat to merge if it improves SAM_OCCT. Merged into `sow/2026-Q4` at `f5218871f8bafd4f619f5225bf2206fdae2d3b8c` from head `88fdefad26430f9f97aa61591d6061d64e1b8d50` (validated content `7a28499`). Build and SPDX passed; no review comments on GitHub. The advisory native check was still running at the merge; the branch ruleset requires no check, and the unit and integration projects do not reference the changed Grasshopper code. Remote branch deleted.
- **Work:** `Validate` checks each shell on its own, so rooms sharing a wall are no longer reported invalid; `CreateAdjacencyClusterByShells` follows the diagnostics standard and gains `diagnosticDetail_`; ribbon exposure and tooltips point to the two entry points; `ReviewRoomSkinGaps` finds ports by name. Changes are under `Grasshopper/`, its tests and the record.
- **Validation:** local 84 Grasshopper, 2,537 unit and 105 filtered integration tests passed. CI does not run the Grasshopper tests. Commands: [component surface record](documentation/Component-Surface-Q4.md). Not tried on a Grasshopper canvas.
- **Trade-off:** `Validate` no longer reports overlaps between shells, and open polysurfaces that only close together are each reported open.
- **Open:** `CreateAdjacencyClusterByShells` types panels against world Z. The `ValidateSpaces` sloped-roof fix is a separate branch, not yet a PR.
- **Next:** merge the sloped-roof PR when ready, then documentation (`docs/Modeling-Guide.md` must describe the two entry points) and committed Generic chain tests.

## Q4 closeout for [#124](https://github.com/SAM-BIM/SAM_OCCT/pull/124) (keep the alignment Warning after a rebuild) · 2026-12-28

- **Status:** the owner asked in chat to merge once the checks passed. Merged into `sow/2026-Q4` at `c9fe3311b832ed9852a07e551ef0267cb42a1c96` from head `7a19640e117969d69b5d022ded0cf58496613fad` (tested code `0ee3365`; the two later commits are record only). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52360655571): 1,135 run, 1,114 passed, 14 known failures, 7 not run, matches the baseline. No review comments on GitHub.
- **Work:** a level merge or storey alignment rebuilt the model without the Warning about faces aligned within 1 mm. `StoreyAlignment` now keeps the movement and `FinishRooms` reports it once and sets `SmallPiecesAligned`. Main files: `StoreyAlignment.cs`, `RecoverRoomSkins.cs`, `RecoverPolygonalSkins.cs`, `RoomSmallPieceIntegrationTests.cs`. Diagnostics only: no geometry, threshold, tolerance, Clean3D, Extend3D or native change.
- **Validation:** local 2,537 unit tests passed; the full native suite matched the baseline on `2fbc355`, and 346 room recovery tests passed after #123 was merged in. Commands: [alignment Warning record](documentation/SolveRooms-Aligned-Warning-Q4.md). Not run in Rhino; Grasshopper tests not run.
- **#123 native result:** its [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52352087908) and the push run on `07aeacc` were cancelled at the owner's request. The run above includes the merged #123 code and passed, so #123's open "read the hosted native result" is closed.
- **Open:** if a merge needs a second alignment, the Warning gives the larger movement, not the sum per corner; no test reaches that case. The other open points of #123 and #122 below still stand, except the lost Warning.
- **Next:** rebuild SAM and rerun the BS2027 tower results (paper due 2027-01-15).

## Q4 closeout for [#123](https://github.com/SAM-BIM/SAM_OCCT/pull/123) (right panel types on tilted outline models) · 2026-12-28

- **Status:** merged into `sow/2026-Q4` at `07aeaccfb790ca897b39dc9414516628cb998e28` from head `4e70399d56787c1f077beefff741e50aad3c68e8` (tested code `9a026f6`; the head adds only documents). Build and SPDX passed on that head. **Owner exception:** the owner chose in chat to merge before the hosted native check finished; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52352087908) was still going at the merge and its result must be read. The full native suite had passed the baseline comparison locally on the tested code. No review comments on GitHub. An independent DeepSeek review, given in chat, found nothing blocking.
- **Work:** outline models tilted by more than 5 degrees got walls typed as floors or roofs. `BuildBoundaries` in `RecoverDeclaredPanels.cs` now types about the building's own vertical. `ApplyGroundConvention` in `RecoveryReport.cs` keeps a pitched roof that the tilt turns past vertical as a roof, on every recovery route and after a level merge. The merge message about panel types (`LevelChecks.cs`) is left only for very steep roofs.
- **Result:** 4,528 tilted runs (0.5 to 85 degrees, bucket 0 and 0.21) match the upright models in type, construction and area. Upright models and both Towers equal Q4: 31 rooms, 23 shared walls, 10 slab pairs, 11 lower levels at 0 and 1 at 0.37.
- **Rhino 9:** SolveRooms, MapInternalConditions, CreateAnalyticalModelByAdjacencyCluster and Check on two Generic models tilted 20 degrees: no errors or warnings.
- **Local validation:** 2,537 unit and 71 Grasshopper tests passed; native 1,131: 1,110 passed, 14 known failures, 7 not run, nothing outside the baseline. Record: [outline panel types](documentation/SolveRooms-Outline-Panel-Types-Q4.md).
- **Open:** from about 88 degrees of tilt, SAM's 2 degree angle limit can leave a floor at or below z = 0 as `FloorExposed` (from the review, not tested). A roof steeper than 60 degrees becomes a wall when levels merge, upright or tilted. Small text points from the review: the `wallLimit` comment (5 degrees in radians, compared with a cosine), and the build step and local comparison program in the record. From the review of #122: the Warning about aligned small faces is lost after a level merge; a separate fix is under way.
- **Next:** read the hosted native result, then rebuild SAM and rerun the BS2027 tower results (paper due 2027-01-15).

## Q4 closeout for [#122](https://github.com/SAM-BIM/SAM_OCCT/pull/122) (SolveRooms keeps small boundary pieces, so rooms stay closed) · 2026-12-28

- **Status:** the owner approved the merge in chat once the checks were green. Merged into `sow/2026-Q4` at `8ebda820d61c34b65cfbcdd7cf47395aca4fe1aa` from head `fe3b099cefb9f1349c2cf9ca6c2bd0376e5e0eb2` (tested code `0398136`). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52335258151). No review comments on GitHub. The coordinating session read the code; its one finding (the old build was not tried when the full build failed) is fixed.
- **Work:** panels below 0.001 m² were dropped, which left a hole in the room. `FinishRooms` in `RecoverRoomSkins.cs` now keeps real small pieces. Faces less than 1 mm apart are aligned by `SmallPieceWeld.cs`, only when a build fails or leaves a piece under 1 mm wide, with a Warning.
- **Result, 232 random models:** without rooms 119 before, 39 after, none lost. Merges refused because a room was lost: 20 before, 0 after. 17 saved models, including both Towers and the three Generic models, give identical reports.
- **Rhino 9:** Tower and TowerTilted at 0 and 0.37: 31 rooms, 23 shared walls, 10 slab panels, 11 and 1 lower levels, no component errors.
- **Local validation:** 2,537 unit and 71 Grasshopper tests passed; native 1,027: 1,006 passed, 14 known failures, 7 not run, nothing outside the baseline. Record: [small pieces](documentation/SolveRooms-Small-Pieces-Q4.md).
- **Open:** alignment can move a corner by up to 2 mm, also on a stamped panel. A few newly solved models switch between two passing results with new panel ids. 39 random models still give no rooms: unexpected adjacency, "lost its original polygon" (`RecoverPolygonalSkins.cs`, also gables over one column of rooms) and changed room count.
- **Next:** wall types on tilted outline models, unfinished and local only on `claude/frosty-ishizaka-703310` (`27c3e5f` plus two uncommitted files). Then rebuild SAM and rerun the BS2027 tower results (paper due 2027-01-15).

## Q4 closeout for [#121](https://github.com/SAM-BIM/SAM_OCCT/pull/121) (SolveRooms merges close levels with `bucketBetweenLevels_`) · 2026-12-28

- **Status:** the owner approved the merge in chat, on condition that the last changes were checked first. Merged into `sow/2026-Q4` at `5fade815ad335750fffdbe300a1aa1bee3cb5e39` from head `a86761baef24afabb8e27a905c6047cd08f325f6` (tested content `bce6a6d`). Build and SPDX passed on that head. Native passed on `f19c8b7` ([run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52297086127)); the head adds only the record document, and its own [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52320130673) was still going at the merge. No review comments on GitHub.
- **Work:** optional input on SAMOCCT.SolveRooms 1.3.1, off when absent or 0. For RoomSkins results, flat floors and ceilings of connected rooms closer than the value become one level. A group moves as a whole or stays as drawn, with the reason. Main files: `LevelGroups.cs`, `LevelAlignment.cs`, `LevelChecks.cs`, `RoomVolume.cs`, `WallPieces.cs`.
- **Owner decisions:** reuse the Solve3D name; unstamped steps smaller than the bucket are merged; a floor may merge down to the ground but never off it, and an underground ceiling may not become an exposed roof.
- **Result:** Tower and TowerTilted at 0.37: 31 rooms, 23 shared walls, 10 slab pairs, 11 lower levels to 1, +29.613 m³. SolveRooms, MapInternalConditions, CreateAnalyticalModelByAdjacencyCluster and Check in Rhino 9: no errors or warnings. Suggested setup: Auto and 0.21; the Towers need 0.37.
- **Review:** three rounds on Tower, TowerTilted and other buildings. Last scores 9.75 each (round 2: 8.75, 8.5, 8.0). Reports are machine-local in `SAM-BIM\review121`, outside Git.
- **Local validation:** 2,532 unit and 71 Grasshopper tests passed; native 1,023: 1,002 passed, 14 known failures, 7 not run, nothing outside the baseline. SAM `74c67019`, SAM_Solver `a208875b`. Record: [SolveRooms levels](documentation/SolveRooms-Movement-Q4.md).
- **Open:** drift or rounded coordinates that give no rooms before the merge; panels under 0.001 m² dropped, which leaves rooms open; wrong panel types on outline models tilted by about 0.15 rad; Diagnostics does not list wall area that only appears or disappears. The bucket has no effect on the Standard method (Home). No thermal check.
- **Next:** separate PRs for the small panels first, then the tilted outline types. Unfinished work for both is local only, on `claude/elated-stonebraker-652bf9` (not committed) and `claude/frosty-ishizaka-703310` (`27c3e5f`). Then rerun the BS2027 tower results on the merged build (paper due 2027-01-15).

## Q4 closeout for [#120](https://github.com/SAM-BIM/SAM_OCCT/pull/120) (Warning when a room lacks a wall, floor or ceiling in the input) · 2026-12-25

- **Status:** the owner approved the merge in chat once the checks were green. Merged into `sow/2026-Q4` at `f1d0777bf941aa292410e9b3f56aa41115363812` from head `4e098870ff4b247f0a121ac9029aa2b1ce553ad7`. Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51683975586). No review comments on GitHub and no independent review.
- **Work:** `OpenRoomCheck` runs after each solve that gives rooms and adds one Warning, `DrawnRoomOpen`, with the positions. `Create.Spaces` and the Standard room workflow pass it on. Nothing is refused and no geometry changes.
- **Result, one panel removed at a time:** Home, 61 external panels cost a room: 53 named, 8 not (cupboards about 0.4 m deep). Whole-level flat: 5 rooms lost, 5 named. No complete reference model is flagged.
- **Local validation:** 2,500 unit tests; native 933: 912 passed, 14 known failures, 7 not run, nothing outside the baseline; Grasshopper 71 passed. SAM `74c67019`, SAM_Solver `a208875b`. Record: [open rooms](documentation/Open-Room-Warning-Q4.md).
- **Open:** not named are rooms that lack more than one side, missing partitions and places less than about 1.2 m deep. A loggia with panels of its own can be named. Towers still returns the partition cavity S-02 as a room and misses two drawn rooms, which a Warning names.
- **Next:** S-02 and the two Towers rooms, after the BS2027 paper (due 2027-01-15).

## Q4 closeout for [#119](https://github.com/SAM-BIM/SAM_OCCT/pull/119) (Create.Spaces gives the same rooms in every panel order and position) · 2026-12-24

- **Status:** the owner approved the merge in chat after an independent check recommended it. Merged into `sow/2026-Q4` at `d9bbb42bf6d08ff8d442cdca9e75eb27da78a8f3` from head `7383417145682fc24ceeb7d3dbc1eea74ddcaa97` (tested content `9779a89`). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51671795997). No review comments on GitHub.
- **Work:** faces that touch nothing and lie outside every closed room no longer refuse the spaces; a Warning gives their positions. A cell that its own faces close, and that holds its own centre and no other cell's, is a room without a second build of the whole model.
- **Result, forced managed, band 0:** the corrected tilted Tower gives 30 spaces for its 30 rooms in all nine recorded cases (28, 30 or refused before).
- **Independent check:** 2,448 unit tests passed; native 921: 900 passed, 14 known failures, 7 not run, nothing outside the baseline. Grasshopper was not repeated. One panel removed at a time, 12 cases of the tilted Tower: six that were refused now give spaces, each with the new Warning. Record and commands: [spaces](documentation/Spaces-Tilted-Invariance-Q4.md).
- **Open:** a room with a missing panel in the input can be lost without a Warning; this was so before. Towers still returns the partition cavity S-02 as a 7.8 m³ room and misses two drawn rooms, which a Warning names.
- **Next:** the Warning for rooms that are open in the input (branch `claude/open-room-warning-q4`).

## Q4 closeout for [#112](https://github.com/SAM-BIM/SAM_OCCT/pull/112), [#117](https://github.com/SAM-BIM/SAM_OCCT/pull/117) and [#118](https://github.com/SAM-BIM/SAM_OCCT/pull/118) (motion-stable Clean3D and Extend3D, stepped walls, endless native run, #93) · 2026-12-24

- **Status:** the owner approved all three and the merge order in chat after independent reviews. #118 merged into the #117 branch at `f1ebd7ff281de5e4c515b079b43b27965aa05956`, #117 into the #112 branch at `5f1e9525ed13fac1d133c8142c749d42c8804e80`, and #112 into `sow/2026-Q4` at `fa451d88ca0cbebd3cec7de419258f81ce14b397` from head `83f5804cc3adb21565577986216b3857a9052e8f`. Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51637002329) matched the updated baseline. No review comments on GitHub.
- **Work:** the same building gives the same rooms when it is moved, turned, tilted or listed in another order. Clean3D ranking, pairing and level grouping no longer depend on order or world axes, and tilted models are conditioned upright (#112). Walls joined from different heights reach the floor or ceiling they were drawn against, within 10 mm (#117). The native library drops a mirrored outer shell before healing, which could make `Create.Spaces` run practically without end (#118).
- **Result, forced managed, as stored:** two-level tilted 44 of 44 rooms (Q4 before: 29); Towers 30 at bands 0 and 0.21 (24 and 27). The default route keeps its rooms.
- **Decisions (owner):** slabs and equal walls meet on their middle plane, so rooms are up to about 1.3 % larger than drawn on the whole-level models. 45 changed expected values and 2 sewn-closure tests accepted; 6 tests check the conforming free-edge count instead of the native one. #112 and #117 reach Q4 together. 31 baseline entries now pass and are removed (52 to 21), none added.
- **Files:** `Panel3DSnapSolver.cs`, `LevelFrame.cs`, `SteppedWallContact.cs`, `ConditionStage.cs`, `ResolveStage.cs`, `CellClassifier.cs`, `OcctCellComplexResult.cs`, `Modify/Solve.cs`, native `CellComplexBuilder.cpp` and `History.cpp`, their tests, `native-test-baseline.json`, `native-test-inventory.txt` (915). Full lists in the records.
- **Local validation, rebuilt native library:** 2,355 unit tests; native 915: 894 passed, 14 known failures, 7 not run; Grasshopper 71 passed. SAM `74c67019`, SAM_Solver `a208875b`. Rhino was not run and solve times were not measured on the combined code. Records and commands: [motion](documentation/Motion-Stable-Panels-Q4.md), [stepped walls](documentation/Stepped-Wall-Contact-Q4.md), [native](documentation/Native-Mirrored-Shell-Q4.md).
- **Deployment:** `SAM.Occt.Native.dll` must be rebuilt and shipped. The ABI version is unchanged, so an old library still loads without a message and can still hang.
- **Open:** Towers still misses two drawn rooms (111.8 and 88.4 m³ at band 0; 88.4 and 61.0 m³ at band 0.21), named in a Warning; Q4 missed them too. Spaces are refused or incomplete for some tilted Towers although all 30 rooms are there. Steep stairs typed `Floor` can lay an upright hall on its side. Slabs drawn twice can come out as `Roof` instead of `Floor` or the reverse; the effect in Tas and gbXML is not tested. The Grasshopper test start-up can deadlock while loading assemblies (seen once; not in hosted CI).
- **Next:** the owner decides whether #93 closes, after a check in Rhino with the rebuilt native library. The tilted Towers spaces are the next separate fix.

## Q4 closeout for [#116](https://github.com/SAM-BIM/SAM_OCCT/pull/116) (warning for drawn rooms lost or joined by a managed solve) · 2026-12-24

- **Status:** owner approved the merge in chat after independent review, once all checks passed. Merged into `sow/2026-Q4` at `6bed6ddf1ac6006d5e22a327be8bfc316ab56f6b` from head `b382d9418760603a352e028a868586d587986dac` (tested code `00e9238`, which includes #115). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51456081737) matched the unchanged baseline (852 tests: 800 passed, 45 known failures, 7 not run). No review comments on GitHub.
- **Work:** a managed solve now compares the closed volumes of the drawing with the solved rooms. It warns about drawn rooms that are missing or joined, and mentions a closed cavity between partitions as information only. The two blockers of the second review are fixed: sampling no longer depends on the model position, and a cavity wall split into several faces is judged as one side.
- **Decisions:** diagnostic only. No geometry, bucket, tolerance, refusal rule, Grasshopper interface, golden value or baseline entry changed.
- **Files:** `DrawnVolumeCheck.cs`, `DrawnVolumeCapture.cs`, `SamplePoints.cs`, `RoomWorkflow.cs`, `Spaces.cs`, `Solve.cs`, `Panel3DSnapSolver.cs`, `SolverDiagnosticExtensions.cs`, `DiagnosticCode.cs`, their unit and native tests, `native-test-inventory.txt` (34 new ids), `TESTING.md`.
- **Local validation:** 2,105 unit tests passed. All 34 new native tests pass, and no other native outcome or message changes against Q4. Grasshopper is unchanged, and 60 of 60 geometry comparisons are identical. See [record and commands](documentation/Drawn-Room-Check-Q4.md).
- **Open:** the check names lost rooms but does not repair them.
- **Next:** #112 (draft) takes this merge. The check exposed a fault there: rooms under a sloping roof are solved wrongly on the forced managed route. The fix and its tests go into #112.

## Q4 closeout for [#115](https://github.com/SAM-BIM/SAM_OCCT/pull/115) (room skins keep shared walls on tilted buildings) · 2026-12-23

- **Status:** owner approved the merge in chat after an independent review recommended it. Merged into `sow/2026-Q4` at `d9db4f82b459eb2a1210842acca0e8e2d5021e98` from head `89f0fccd3cf2df84fec7824aeeee624b6aa363bb` (tested code `208c57f`). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51334750220) matched the unchanged baseline (818 tests: 766 passed, 45 known failures, 7 not run). No review comments on GitHub.
- **Work:** `RecoverRoomSkins` found caps and walls by world Z and lost shared walls without a message above about 20 degrees of tilt. The vertical now comes from the declared floor panels (roofs if there are none), and all three room-skin routes use it for the gap limits. The Tower gives 31 rooms, 23 shared walls and 10 shared slabs at every tilt tested, 0 to 89 degrees.
- **Decisions:** world Z is kept when it fits the walls as well, so ramped floors and pitched roofs stay upright. Exposed panels of box rooms are oriented outward from the room centre. No port, GUID, default, diagnostic code, golden value or baseline entry changed.
- **Files:** `RecoverRoomSkins.cs`, `RecoverPolygonalSkins.cs`, `BuildingUpTests.cs`, `DeclaredPanelRecoveryTests.cs`, `native-test-inventory.txt` (63 new ids).
- **Local validation:** 2,004 unit, 133 native recovery and 27 room-related Grasshopper tests passed; 41 of the 63 new native cases fail on the old code. Output for the upright Tower and the existing TowerTilted input is unchanged. The full native suite ran only in the hosted check. See [record and commands](documentation/Tilted-Room-Skins-Q4.md); its Tower input is machine-local.
- **Open:** tilts of 90 degrees or more are not supported. SAM `UpdatePanelTypes` can label a shared wall more than 2 degrees off vertical as a floor. The polyhedral route still drops walls that are not parallel within 1 µm, without a warning.
- **Next:** #116 is updated with this merge, retested and then merged. #112 (draft) stays on hold; it edits the same test inventory.

## Q4 closeout for [#113](https://github.com/SAM-BIM/SAM_OCCT/pull/113) (`closeGapsUpTo_`: which floor and roof openings are closed) · 2026-12-23

- **Status:** owner instructed the merge in chat. Merged into `sow/2026-Q4` at `4793d880ead942011d038da179acf7244e30fdbe` from head `103d17e04b12856e71b6b733d8ca532324f0bc14` (tested code `85a1b58`). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51311595082) matched the unchanged baseline (703 passed, 45 known failures, 7 not run) with SAM `74c67019` and SAM_Solver `a208875b`. No review comments on GitHub; three independent reviews were handled in the PR.
- **Work:** `Clean3D` (0.8.0) and `Extend3D` (0.12.0) no longer fill floor and roof openings silently. An opening covered by an Air panel stays open and the panel is carried through; any other is closed only up to `closeGapsUpTo_`, with a Warning either way. New components start at 0 (keep every opening). Saved definitions without the input, older API calls, `Solve3D` and `SolveRooms` keep closing every uncovered opening. With `fillMargin_` 0 the openings left are reported.
- **Decisions (owner):** closing gaps is an optional compatibility mode (2026-12-22). The change for saved definitions with Air panels is accepted: explicitly defined Air boundaries are preserved, including the floor openings they cover (2026-12-23; the PR record still says pending). No tolerance, golden value or baseline entry changed.
- **Files:** `CapOpenings.cs` (new), `SnappedPanel.cs`, `SnapStage.cs`, `ConditionStage.cs`, `Panel3DSnapSolver.cs`, `Modify/Solve.cs`, `RoomWorkflow.cs`, `SolverReportFormat.cs`, `SolverComponentDefaults.cs`, the two components, `CapOpeningTests.cs`, `CapOpeningIntegrationTests.cs`, `native-test-inventory.txt` and three component test files.
- **Local validation:** 1,993 unit and 71 component tests passed; the native suite matches with and without SAM-BIM/SAM#248; 40 building replays unchanged. Softhouse with stair Air panels: 59 rooms and 3 of 3 stairs without a limit, 54 and 2 of 3 at 0.4 m, 42 or 43 and 0 of 3 at 0. See [record and commands](documentation/Cap-Openings-Air-Q4.md).
- **Open:** no width is shown to be safe in general. The 42 or 43 rooms depend on face order (#93). `Solve3D` has no limit input and can close openings kept earlier, with a Warning. #112 (draft) touches the same files and has to rerun the native suite.
- **Next:** the owner decides on SAM-BIM/SAM#248, which was waiting for this merge.

## Q4 closeout for [#114](https://github.com/SAM-BIM/SAM_OCCT/pull/114) (Create.Spaces closure gate ignores edge-count noise) · 2026-12-23

- **Status:** owner instructed the merge in chat. Merged into `sow/2026-Q4` at `e87afd9fbc6d6478435e2a0a0342d08c6acc6ecd` from head `d4048e6693a1d4fd829557dead4c6f62ec5bfdda` (tested code `b051d6e`). Build, SPDX and native passed on that head; [native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/51189613501) matched the unchanged baseline (681 passed, 45 known failures, 7 not run) with SAM `74c67019` and SAM_Solver `a208875b`. No review comments appeared.
- **Work:** `Create.Spaces` refuses only when the native free-edge count is above 0 and the order-independent conforming count is not 0; an unknown count (-1) still refuses, and an ignored native count is recorded as Info. This repairs `Spaces_TwoLevelTiltedManagedPath_CreatesSpacesNowThatThePostMergeKeepsEveryCell`, red since SAM-BIM/SAM_Solver#18. Local: unit tests 1,894/1,894; the native suite matches with both SAM_Solver versions.
- **Decision:** narrows OD-A of #103 for this one gate; every solver decision still reads the native count. No tolerance, golden value or baseline entry changed.
- **Files:** `Create/Spaces.cs`, comments in `ClosureSignature3D.cs` and `Panel3DSnapSolver.cs`, `CreateSpacesTests.cs`, `CreateSpacesIntegrationTests.cs`, `native-test-inventory.txt`, `TESTING.md`. See [record and commands](documentation/Spaces-Closure-Gate-Noise-Q4.md).
- **Open:** the gate checks closure, not completeness. In a 90-case sweep Q4 already accepted 41 results with a lost room and this adds 8. A completeness check would be a separate change.
- **Next:** rerun the native check of draft #113 on this base, then the owner decides on #113 (including the change for saved definitions with Air panels), followed by SAM-BIM/SAM#248.

## Q4 closeout for [#111](https://github.com/SAM-BIM/SAM_OCCT/pull/111) (exact cap overlap, #93 OD-5) · 2026-12-17

- Owner approved merge into `sow/2026-Q4` at `e37d86b56162b73bccb04ff67be19dbd22830ffc` from `9f7708618f12ce5e6d32489b4825a9f45feaadce`. Tested code `9b3560c`. Build, SPDX and native passed. [Native run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/50149603144) matched the unchanged baseline (679 passed, 45 failed, 7 skipped).
- SnappedPanel now intersects projected cap polygons with holes. Review added rejection of empty holes and malformed vertices. Unit tests 1,882/1,882. Room replay matched Q4 including both towers and Home. Simple gates cost more and one Face3D-home record kind changes. See [record and commands](documentation/Clean3D-Exact-Cap-Overlap-Q4.md).
- #93 stays open (21 managed and 10 nine-space motion failures). Next trace North0/North1 ownership and Extend3D cover before combining ranking and midplane. Use the owner decisions in `5aaaac0:documentation/Clean3D-Ranking-Midplane-Exact-Q4.md` for decision numbering. OD-4 stays deferred.

## Q4 closeout for [#108](https://github.com/SAM-BIM/SAM_OCCT/pull/108) (storey alignment and shared-vertex repair) · 2026-12-17

- Owner instructed the merge in chat. Merged into `sow/2026-Q4` at `b4a45bb446e8650e06026227903b8b85013bf236` from head `44632f4de7404e3833511bd2a9dec8e2f09deac4` (tested code `e2830e7`). Build, SPDX and native passed on that head (native run 50104980946: 731 tests, 679 passed / 45 failed / 7 not run, MATCHES BASELINE). No Codex review appeared.
- SolveRooms 1.3.0: the optional `_alignment_` input gains `Storey` (list offsets, or move explicitly approved floor/ceiling pairs along the building's local up axis within a travel limit). No port, order or GUID change. Standard gains a shared-native-vertex retry for open candidates plus reverse correspondence/volume/owner checks. See [documentation/Room-Alignment-Q4.md](documentation/Room-Alignment-Q4.md) and [documentation/Shared-Vertex-Repair-Q4.md](documentation/Shared-Vertex-Repair-Q4.md).
- Result: Tower and Tilted Tower align 21 rooms to 3.010 m (0 mm residual, max correction 362.7 mm), keeping 31 closed rooms, 23 shared walls and 10 shared slabs; the 10 upper rooms keep their elevations. Pitched L-shape, split levels and Home refuse the tower request and keep the baseline. Not a motion-invariance fix.
- **Next step** — #93 stays separate: the owner chooses a #93 option (see the #110 entry below).

## Q4 closeout for [#110](https://github.com/SAM-BIM/SAM_OCCT/pull/110) (rigid-motion invariance suite, #93/#92) · 2026-12-17

- Owner instructed the merge in chat. Merged into `sow/2026-Q4` at `358c4e4601b6f50e358af90df3c9ea632b552fd3` from head `e21067d79476d49f77bf59b2b72229cc4829f74f` (rebased onto #109's closeout `c630157`). Build, SPDX and native passed on that head (native run 50075982305: 688 tests, 636 passed / 45 failed / 7 not run, MATCHES BASELINE). The owner created the `native-baseline-approved` label and it was applied, approving the 30 added entries. No Codex review appeared.
- New `RigidMotion.cs` and `MotionInvarianceIntegrationTests.cs`: 5 Table 2 fixtures × default/managed route × 6 motions (translate, translate 10 km, rotate 1/45/90/180°). Each case compares room count, room-to-cell mapping, centres (5 mm), volumes and shared boundaries after the inverse motion. Nine-space wall capture gains 4 motions. A machine-local-model theory runs only when `SAM_OCCT_MOTION_PRIVATE_FIXTURE` is set (5 not-run in CI). Product code is unchanged.
- Result: default route invariant 30/30. Managed route 9/30 (tilted-two-spaces 3/6, whole-level-flat 3/6, whole-level-tilted 3/6, two-level-tilted 0/6, towers 0/6) and nine-space 0/10. The 25 new managed failures are known failures under #93; a fix turns them into UNEXPECTED_PASS, after which their baseline entries are removed. See [documentation/Motion-Invariance-Suite-Q4.md](documentation/Motion-Invariance-Suite-Q4.md).
- **Next step** — owner chooses a #93 option (recorded on `claude/93-ranking-midplane-exact-q4`, `documentation/Clean3D-Ranking-Midplane-Exact-Q4.md` at `5aaaac0`). A draft implementation prompt (default: land step X alone, then investigate the Extend3D cover and stop) is machine-local in the session notes folder. Open #108 has not yet run the native check; rebase it onto this merge.

## Q4 closeout for [#109](https://github.com/SAM-BIM/SAM_OCCT/pull/109) (native integration tests in hosted CI, #92) · 2026-12-17

- Owner instructed the merge in chat. Merged into `sow/2026-Q4` at `5af7331aa2f277861c12d3a9471644a82572c36d` from head `def596c6fb15536da7444cd74c87bd8e4f042567`. Base had not moved since the head was tested. GitHub build, SPDX and native passed on that head (run 50054700704). No Codex review appeared. A self-review found 5 issues, all fixed before merge.
- New `native-tests.yml` builds the native bridge from release asset `occt-sdk-8.0.0-vc14-64` (cached in C:\OCCT), runs all 619 integration tests and compares the TRX with `Testing/SAM.OCCT.IntegrationTests/native-test-baseline.json`. The baseline lists 22 known results (17 managed, 3 raw, 2 not run), each linked to an issue. New failures, unexpected passes or skips, missing tests and aborted runs fail the job. Added baseline entries need the `native-baseline-approved` label, which does not exist yet. The check is advisory, not required. It takes about 34 minutes.
- Scripts: `tools/ci/Compare-NativeBaseline.ps1`, `New-NativeBaseline.ps1`, `Test-CompareNativeBaseline.ps1` (25 self-test cases, pass under PS 5.1 and pwsh 7). The hosted result (597 passed / 20 failed / 2 not run) was identical to the local run on `0090ff5`. See [documentation/Native-Tests-CI-Q4.md](documentation/Native-Tests-CI-Q4.md).
- **Next step** — rebase stacked #110 (rigid-motion invariance suite) onto this merge. Owner creates the `native-baseline-approved` label and applies it to #110 to accept its 30 added managed-route known failures under #93.

## Q4 closeout for [#107](https://github.com/SAM-BIM/SAM_OCCT/pull/107) · 2026-12-16

- Owner approved after independent review. Merged into `sow/2026-Q4` after #105 and #106 at `53c9a43966e8f7859afcc834d4941bbf94e79dd9`. GitHub build and SPDX passed on `f2a34c11ace9f6c7dbdae62a50a561166726320f`. Only the record changed after tested code `2903ed0d3bf071a4a661b5f12726095a6b1637ea`. Merge tree matches the reviewed head.
- RoomWorkflow.cs, RoomSkinGapReview.cs, RecoverDeclaredPanels.cs, RecoverRoomSkins.cs, SAMOCCTSolveRooms.cs and four test files add SolveRooms 1.1.1, automatic or manual routing and optional bucket trials on copies (default off). Routing refusals remain blocked. Retries preserve the resolved workflow and guards. Incomplete screens apply nothing. A passing trial can replace a failed routed solve. Replacing a passing original requires the same room count and more shared walls. Neither check establishes room identity, unchanged volumes or joint intent.
- Independent Release rerun with redirected APPDATA, staged SAM and SAM_Solver dependencies and ABI v5 runtime passed 1,716 unit, 67 Grasshopper and 46 focused integration tests with zero skips. The 0.5312 m joint regression stayed blocked on ambiguous input at expected counts 0 and 2. Rhino 9 V7 replay with isolated assemblies matched 76/76 expected rows, Tas off. Rhino volumes unavailable. Full native suite and Tas simulation not run. See [commands, files and validation limits](documentation/Room-Workflows-Q4.md). Selector, runtime and replay logs are machine-local.
- **Next step** — define how to identify a common design elevation before adding level alignment. Auto → RoomSkins pairs opposing boundaries. It does not impose one roof height per storey. Native check with two adjacent 3 m deep rooms at x = 0–4 and 4.2–8 m, both floors at z = 10 m, first roof at 13 m and second at 13.008 or 13.030 m, retained both heights with one shared wall and gap closing off or on. Distinguish modelling noise from intentional split levels, stepped roofs and slopes before simulation.

## Q4 closeouts for [#106](https://github.com/SAM-BIM/SAM_OCCT/pull/106) and [#105](https://github.com/SAM-BIM/SAM_OCCT/pull/105) · 2026-12-16

Owner approved both merges into sow/2026-Q4. Windows build and SPDX passed on both final heads.

- #105 merged at 3a7c72b87dd08c4b13c8f24bdf5050730c2cf988 from 4c93730e2b4972bae6c4907e287f4c742262c76c onto 57b5c69. Tested 6dacbc11ad065b771c7d9a018e01991418f39621. Solve3D 0.8.1 opt-in polygonal room recovery, RecoverDeclaredPanels and RecoveryReport with ground, exclusion, sliver and ignored-input diagnostics. Five examples yielded 3/3/2/31/31 rooms after input corrections. Review z=0 ground, ambiguous exclusions and narrow strips before simulation. Native suite had the same 20 failures and two skips as 4b07754. [Files, assumptions and reproduction](documentation/Declared-Panel-Recovery-Q4.md).
- #106 merged at b9d7424c6f1081a5f8f4fde25cd67cd0b3eb2306 from a4626b8ffb3e7c0fa95953e24d9c35e5a4f7563c onto #105. Tested 05a21dc8325ed96afaecffaa553e239c06f1b19c. RoomSkinGapReview and SAMOCCTReviewRoomSkinGaps 1.0.2 with persisted right-click approvals on panel copies. Intentional gaps require user judgement. [Tests and files](documentation/Room-Skin-Gap-Review-Q4.md) and [usage](documentation/ReviewRoomSkinGaps.md).
- Combined merge tree d2b75030325331b7c70ce4bca0a87d970699f97e verified locally with redirected APPDATA, staged SAM/SAM_Solver and native bridge. Run dotnet test Testing/SAM.OCCT.UnitTests -c Release -m:1 (1668 passed), repeat for GrasshopperTests (64 passed) and IntegrationTests with --filter "FullyQualifiedName~DeclaredPanelRecoveryTests|FullyQualifiedName~RecoveryGroundAndReportIntegrationTests" (38 passed). No skips in these runs. No combined full native suite, deployment or Tas run.
- Next develop workflow selection and room validation separately, checking Softhouse and Revit Home order sensitivity.

## Q4 closeout for SAM_OCCT#104 (presentation-independent cap overlap gates, #93 OD-1) · 2026-12-15

- **PR and status.** [SAM_OCCT#104](https://github.com/SAM-BIM/SAM_OCCT/pull/104) was merged into `sow/2026-Q4` at `00d306355127e32e3ca436b467caa99270f424b2` with owner approval ("mark it ready for review and merge it").
  - Its parents are Q4 `1952f5999f0f4b7223eb726491a1e9209d488e5c` and approved head `eaacb1b2fad3fd1876adf409888604d0bcd21aaf`. The merge tree matches the approved head.
  - Tested content is `8fe42110e598688c63cc7acaf87d31c99ded6e65`; only documentation commits follow it.
  - The earlier tested content (`a814dc3`, `5d0d0dd`, `352bc41`) was superseded after three independent reviews.
  - **#93 stays open** for the ranking work (OD-1 partial scope).
- **Work.** The cap overlap gates in `SnappedPanel.cs` (`OverlapsInPlane`, `InPlaneOverlapRatio`, `InPlaneOverlapRatioVsSmaller`) no longer depend on list order, rotation in plan or translation:
  - Each pair is projected onto its bisecting-normal plane. Every projected edge longer than 1e-6 m gives a frame, and the ratio is the minimum over the frames.
  - A pair is read as walls (`FootprintBounds`, as in #103) only if both normals have |Z| < sin 20°.
  - Each boundary is projected once per call, and repeated frame directions are dropped.
  - No golden changed.
  - Files: `SAM.Geometry.OCCT.Solver/Classes/SnappedPanel.cs`, `Testing/SAM.OCCT.UnitTests/InPlaneCapFrameTests.cs`, `Testing/SAM.OCCT.IntegrationTests/Clean3DCapFrameIntegrationTests.cs`.
  - Record: [documentation/Clean3D-Presentation-Independence-Q4.md](documentation/Clean3D-Presentation-Independence-Q4.md).
- **Decisions.**
  - **OD-1 (accepted 2026-12-14):** #104 is limited to the cap gates.
  - **F1 (accepted as a recorded limit, 2026-12-15):** one short edge that is not aligned with the footprint can lower the ratio sharply. A 20 × 2 m corridor with 51 % true overlap reads 0.3075. Six tests pin this.
  - **OD-2 to OD-5 are open.** OD-5 is exact polygon-overlap area for the cap gates.
  - The unfinished ranking variant is on branch `claude/93-tiebreak-variant-evidence` (`6b25069`).
- **Validation.** Local Release runs at `8fe4211` on both ABI 5 bridges (rebuilt `70a1759b…`, exact `c993df64…`):
  - Unit 1,618/1,618 and Grasshopper 43/43.
  - Focused native 254 pass and 8 fail on each bridge; full native 551 pass, 20 fail and 2 skipped. All the failures are inherited.
  - Every test result and failure message is the same as at `352bc41`, apart from the 26 new unit tests.
  - Towers Clean3D gives 160/160 clean panels.
  - The gate triple on 400-vertex caps takes 2.4 ms, against 86.5 ms at `352bc41`.
  - An independent read-only check accepted F2 and F3 with no findings.
  - On GitHub, [Windows build](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49520125781) and [SPDX](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49520125874) passed on the approved head. GitHub started a separate Windows build on the merge commit ([run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49536176497)). Hosted CI runs managed tests only (#92).
  - Evidence is machine-local in `SAM-BIM/.work-occt-93-20261214/`: `independent-352bc41/REPORT.md` holds the review and harness, and `check-8fe4211/REPORT.md` the check.
- **Risks.**
  - F1, above.
  - The new ratio is more conservative than #103's on footprints with non-orthogonal edges. On 4,000 random cap pairs it changes 774 decisions at the 0.5 gate, all from snap to no snap. It is closer to the true overlap on average (RMS error 0.074 against 0.121).
  - The 20° wall/cap threshold and the world Z axis are still hard-coded.
  - The cost is still quadratic in the number of vertices: 1,600-vertex footprints take 32 ms per gate triple.
- **Next step.** Decide OD-2 to OD-5 together, so that the goldens are re-pinned once. Then continue #93 on a new branch from `claude/93-tiebreak-variant-evidence`:
  1. Remove the `DEBUG-93` switches.
  2. Implement the chosen survivor rule, and exact-area overlap if OD-5 is accepted.
  3. Re-pin the listed goldens with before/after evidence.

  Suggested setup: Claude Opus, high effort, Build mode, a new session.

## Q4 closeout for SAM_OCCT#103 (order-independent free-edge measure, #102) · 2026-12-14

- **PR and status.** [SAM_OCCT#103](https://github.com/SAM-BIM/SAM_OCCT/pull/103) merged into `sow/2026-Q4` at `abb7864fd6926bbc4340f174180ee815437d7e91` with owner approval ("Accept OD-B, mark ready and merge once the build passes"). Its parents are Q4 `c77a31b72b51849ccca1658962c55cd6c82e978e` and approved head `e4c1fc0b71d8935abe0ec1903cf3afc18992454f`. The merge tree matches the approved head. Tested source `a4c415e` precedes documentation-only commits. OD-A to OD-E were accepted on 2026-12-14. #102 is fixed by this PR.
- **Work.** `Query.ConformingFreeEdges` (`OcctEdgeConformity`) clusters vertices transitively within `EffectiveSewingTolerance` and splits edges at vertices lying on them. Each edge is split in a fixed direction, and ambiguous splits at the same projected position form one group joined to both neighbours. It counts sub-edges used by exactly one face, each face once per sub-edge across its loops. The solver records it as `ClosureSignature3D.ConformingFreeEdgeCount` beside the native `NakedEdgeCount`. The native count was order-dependent because it sews faces in list order, so at three- and four-face junctions the leftover copy depends on order, and it ignores faces that join no shell. Files: `ClosureSignature3D.cs`, `Panel3DSnapSolver.cs`, `OcctEdgeConformity.cs`, `OcctOpenShellAnalysis.cs`, `ConformingFreeEdges.cs`, plus tests. Record: [documentation/Order-Independent-Free-Edges-Q4.md](documentation/Order-Independent-Free-Edges-Q4.md); machine-local evidence is in `SAM-BIM/.work-occt-102-20261214/`.
- **Decisions.**
  - **OD-A:** the native count stays the solver decision input; no golden is re-pinned.
  - **OD-B:** the conforming count is the pass/fail free-edge figure in validation records and new tests.
  - **OD-C:** the glue guard is unchanged.
  - **OD-D:** loose retained faces count.
  - **OD-E:** transitive clustering is accepted for this observational measure; a cluster can span more than one tolerance.
- **Validation.** Local Release runs at `a4c415e` on both ABI 5 bridges (rebuilt `70a1759b…`, exact `c993df64…`). In 17 orders and motions per solve, conforming free edges are Face3D-home 0, Revit-home-panels R45 22 and towers 92 every time; native counts ranged 0–35, 2–32 and 0. The independent probe gives 13/9/1 edges/free/non-manifold in every presentation, and its 5 mm loose face gives 1 free and 0 non-manifold. Unit 1,528/1,528; Grasshopper 43/43; focused native 254/262 on each bridge; full native 550/572 with the 20 inherited failures and 2 skips. Every existing test kept its outcome and message against #101; all new tests pass. The independent audit is byte-identical to #101. There is no measurable runtime cost (Benchmark1500 2.89 s against 3.05 s). [Windows](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49365243707) and SPDX passed on the approved head; GitHub started a separate Windows build on the merge commit ([run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49366400045)). Hosted CI runs managed tests only (#92).
- **Risks.** Solver decisions still read the order-dependent native count. Distances exactly at the tolerance can fall either side after a motion. A face's own slit edge reads as free.
- **Next step.** #93 (Clean3D position and order dependence) is in progress on its own branch and should use the conforming count as its free-edge figure. Switching the solver decisions to the conforming count (OD-A) would be a separate PR with a fixture sweep.

## Q4 closeout for SAM_OCCT#101 (adjacency-aware coplanar post-merge, #95) · 2026-12-14

- **PR and status.** [SAM_OCCT#101](https://github.com/SAM-BIM/SAM_OCCT/pull/101) merged into `sow/2026-Q4` at `5ca4b66f21979f5972c3f5af2cacbaec83dff356` with owner approval ("Merge it once the build passes"). Its parents are Q4 `596cbffdc8e8ec6a56e438be542a79d61c97cb40` and approved head `d2b359ebf6d6d0866a7da2fd6ae2d7ba73f28ba6`. The merge tree matches the approved head. Tested source `0ccce8400e952a8ae0261515197a5867933f0c10` precedes documentation-only commits. The owner accepted OD-1 to OD-7 on 2026-12-14 ("Accept OD-7"; "Accept OD-1 to OD-6, mark ready"). #95 is fixed by this PR.
- **Work.** On a decode whose rooms are all closed, the managed coplanar post-merge reverts every group that joins faces of different rooms (`PostMergeGuard.RestrictToCellSets`, keyed by each pre-merge face's owner cell and cell set from the decode's flat ordinals) and keeps a remaining same-room merge only if it preserves every room and leaves no free edge. Closed decoded rooms are reported when the appended retained faces would lose rooms. New Info diagnostic `CoplanarMergeRestricted` (appended to the enum). OD-6: the #100 coverage-off sew screen now also escalates on unused face area for independent rebuilds (not for the solver's `SkipTighterPartitionSew` conditioning decodes), so a sew build that silently drops whole rooms goes to the existing validated direct fallback. Files: `Panel3DSnapSolver.cs`, `PostMergeGuard.cs`, `ResolveStage.cs`, `DiagnosticCode.cs`, `OcctCellComplexBuilder.cs`, plus tests. Partition-copy attribution needed no change (#99 already holds). The [validation record](documentation/Coplanar-Post-Merge-Adjacency-Q4.md) has the cause, decisions, reproduction commands and machine-local evidence paths (`SAM-BIM/.work-occt-95-20261214/`).
- **Validation.** Local Release builds of `0ccce84` on both ABI 5 bridges (rebuilt `70a1759b…`, exact `c993df64…`, loaded hashes logged): Face3D-home keeps 20 closed rooms with no Air panel in every position (base: Air panels, 25 cells at R45), as stored 160 faces and 0 free edges, the reversed solve 21 → 7 measured free edges. Revit-home-panels workflow A rebuilds all 7 rooms at 158.222 m³ (was 4 rooms, 84.163 m³). The #94/#100 audit is unchanged (20/20, 22/22, 44/44, 0.21 m 22/22 with coverage on and off). Unit 1,508/1,508; Grasshopper 43/43; focused native 242/250 on each bridge (8 inherited); full native 538/560 with 20 inherited failures and 2 skips. Against saved Q4 the only outcome change is AdjacencyCluster-home parity, now passing. [Windows](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49350216597) and SPDX passed on the approved head; GitHub started a separate Windows build on the merge commit ([run](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49352018449)). Hosted CI runs managed tests only (#92).
- **Risks.** Forced-managed panel counts rise (whole-level-flat 236 → 259). Measured free edges stay face-order dependent (OD-2). Forced-managed two-level-tilted R45 reports 29 rooms with 20 free edges from loose retained faces (OD-4). Coverage-off rebuilds with unused faces cost +30 to +340 ms (OD-7). The only end-to-end `SpacesRefused` fixture was removed; the rule stays unit-tested (OD-3). The restriction runs unrestricted, with a Warning, when the decode cannot address the pre-merge faces.
- **Next step.** Close #95 against this merge. Consider the OD-2 follow-up (an order-independent free-edge measure). Release packaging must pair the ABI 5 bridge with the matching managed build; SAM_Deploy remains separate.

## Q4 closeout for SAM_OCCT#100 (sewn rebuild under-split recovery, #94) · 2026-12-14

- **PR and status.** [SAM_OCCT#100](https://github.com/SAM-BIM/SAM_OCCT/pull/100) merged into `sow/2026-Q4` at `7ff52150af6aa013eee37ae14cdf54a102776a82` with owner approval ("Merge it once the build passes"). Its parents are Q4 baseline `c13c55e187b3e94ae1fc44c4038577e9dcfbec06` and approved head `cb357c509bd0abd56592980814e4b17fca12c0d9`. The merge tree matches the approved head. Tested source `055145db4dfc076faab4b6115710288335aac883` precedes two documentation commits. The owner accepted the five behaviour changes and the ~12 % coverage-off runtime cost before the PR was marked ready.
- **Work.** A sew build with input faces cutting through its cells is replaced by a direct build that passes the existing stand-alone replacement checks. With coverage checking off, every public caller's sew build gets a managed signed-volume and face-coverage screen (`SewBuildNeedsValidation`); an inverted cell or a cutting face runs the validated adoption. The solver's internal face-preserving builds (`PreserveFacesInRawSew`) are not screened. Under `RetainTopology` a verified direct build is rebuilt as a live handle and adopted only if its rooms match one-to-one at the glue band; otherwise the build fails closed with `SAM_OCCT_BUILD_REJECTED`. Five tests that pinned the old outcomes were updated (two house cases, the sew-guard RetainTopology case, history export, the EastSouth 0.20 m sweep). The [validation record](documentation/Sewn-Rebuild-Under-Split-Q4.md) holds the cause, the 16-case matrix, the reproduction commands and the machine-local evidence paths.
- **Validation.** All local Release runs used the saved SAM `4a43dc41` and SAM_Solver `fd63b467` references. The Face3D-home matrix (both input orders × `AvoidInternalShapes` × `ValidateSewCoverage` × `RetainTopology`) recovered 20 rooms in all 16 cases on both ABI 5 bridges (exact `c993df64…`, rebuilt `70a1759b…`). Every room closed at 1 mm and matched the direct rebuild within 1 mm and 0.001 m³, with a live handle in every `RetainTopology` case. Unit 1,486/1,486, Grasshopper 43/43 and focused native 209/209 on each bridge passed. Full native ran 552 cases: 529 passed, with the inherited 21 failures and 2 skips. All 533 identities shared with the c13c55e review run kept their outcome and message, and there were no new failures or skips against the saved Q4 baseline. The review's independent audit was identical to Q4 apart from the reversed sewn rebuild, which went from 13 to 20/20 rooms. [Windows](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49310416772) and SPDX passed on the approved head. GitHub started a separate [Windows build](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49320808558) on the merge commit.
- **Risks.** The coverage-off screen skips the native disjointness proof, so overlapping sew cells that cover every face are still kept; one Revit-home offset hits this. An under-split with no verified alternative is still returned with `SAM_OCCT_BUILD_UNRELIABLE`. Sew-heavy coverage-off workflows ran about 12 % longer in paired runs. The reversed solve's 21 free edges remain under #95.
- **Next step.** Continue #95 (order-sensitive free edges on the reversed solve). Release packaging must pair the ABI 5 bridge with the matching managed build; SAM_Deploy remains separate.

## Q4 closeout for SAM_OCCT#99 (coplanar room boundaries and opening ownership, #95) · 2026-12-13

- **PR and status.** [SAM_OCCT#99](https://github.com/SAM-BIM/SAM_OCCT/pull/99) merged into `sow/2026-Q4` at `790a6ebb1cb021a606fe06557754118438293738` with owner approval. Its parents are Q4 baseline `4651db5bc5fc3037fa44048631302e46b1969a99` and approved head `301f4c5a62f6a8a64fe784962aa5f24a58567ebd`. The merge tree matches the approved head. Tested source `2f405399e5e8b0b38ebffe17a65e7320bfaa4fb5` precedes two documentation commits.
- **Work.** The solver retains room-side boundaries, constructions and aperture hosts through coplanar consolidation and sewing recovery. The follow-up fixes envelope classification and measures free edges on the final managed faces. Both box rooms classify Interior. Face3D-home retains 20 rooms and 160 faces, with zero free edges measured by the solver and by a separate validation call on the published order. The [validation record](documentation/Coplanar-Room-Boundaries-Q4.md) contains the reproduction commands and identifies three direct-fallback audit results, including the nine solver-reported tower edges.
- **Validation.** The pinned local ABI 5 run recorded 513 passes, 21 inherited failures and two unchanged skips across 536 cases. All 1,481 Release unit tests, 15 focused native checks and two Q4 controls passed. At 0.21 m, all 22 rooms closed at 1 mm and matched the direct rebuild one-to-one. The separate 22- and 44-room sewn cases and both managed safeguards passed. [Windows](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49102408974) and [SPDX](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49102408976) passed on the approved head. GitHub started a separate [Windows build](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/49103219696) on the merge commit.
- **Next step.** Verify that release packaging pairs the ABI 5 bridge with the matching managed build. The native free-edge measurement remains sensitive to face order.

## Q4 closeout for SAM_OCCT#98 (raw sewing and room partition guard, #94) · 2026-12-11

- **PR and status.** [SAM_OCCT#98](https://github.com/SAM-BIM/SAM_OCCT/pull/98) merged into `sow/2026-Q4` at `eec566594d94b1623af70e8f8a35eb520ba22fb1` with owner approval. Its parents are `41db061193c8ffe103e3c02f00e1e458b806565b` and the approved `1d0bf9d086af856ca4f608776fc332a1cbfa8982`. The merge tree matches the approved head.
- **Changes.** The raw solver uses an additive ABI 5 export to retain loose faces during sewing. It checks for input dividers before adopting raw cells and falls back to the existing managed route when it detects an under-split. The change touches native sewing and its ABI, the managed build options and raw adoption path, and the integration tests. See the [validation record](documentation/Raw-Sewing-Partition-Guard-Q4.md) for the tested commit, commands, assembly pins and evidence paths.
- **Validation.** The translated flat fixture retained all 22 rooms across three input orders. Face3D-home retained the 20-room managed result. Local Release unit tests passed 1,481 of 1,481. The 527-case native comparison combined eight focused reruns with 519 saved results for 504 passes, 21 inherited failures with matching diagnostics and two skips. The PR head passed Windows Build and SPDX. The post-merge [Windows Build](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/48860564004) passed on `eec5665`. The hosted build covers managed code and the saved local runs cover the native change.
- **Next step.** Verify that deployment packages the ABI 5 native bridge with the matching managed build before release. The partition check remains a geometric heuristic.

## Q4 closeout: SAM_OCCT#97 (preserve wall material during Extend3D fallback, #96) - 2026-12-11

- **PR/status:** [SAM_OCCT#97](https://github.com/SAM-BIM/SAM_OCCT/pull/97) merged into `sow/2026-Q4` at `709e92af61c2bf5370e4f7de1007ae80abd02389` on 2026-12-11 at 09:47 UTC with owner approval. The merge used `--merge --match-head-commit 509217f23be7168fc4494c2a4c14ad1edd8b4762`; its parents are `4425901` and the approved head, and its tree matches that head. Hosted Windows build and SPDX passed on the PR head, with no unresolved GitHub review threads.
- **Work:** `SnappedPanel.cs` preserves wall material and matches opening loops before adopting a plane-ops extension. It can retry an exterior weld within five times tolerance per stored vertex. Two-ended footprint updates commit geometry and telemetry together, and boundary-sharing door openings retain their stored loops. Code and regression tests were validated at `0fb40ed82d560380d0b29816e28b405e268f3ec1`. Subsequent commits update the [validation record](documentation/Extend3D-Bounded-Fallback-Q4.md).
- **Validation:** local Release 1,481/1,481 unit, 9/9 focused native and 43/43 Grasshopper tests. The full 523-case pinned native comparison moved six motion failures to passing, from 491 to 497 passes. The same 24 inherited failure messages and two skips remained on the candidate. A second unfiltered run reproduced the result. The post-merge [Build (Windows)](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/48757427932) passed on `709e92af`. The hosted build runs managed checks. The native OCCT comparison ran locally.
- **Follow-up:** repeat the combined Clean3D-to-Extend3D regression after the A change. The generic Split contract remains tracked in SAM-BIM/SAM#245. Deployment remains a separate owner decision.

## Q4 closeout: SAM_OCCT#84 + #91 (Extend3D no invented walls with shallow-junction rule; Clean3D rule (b) bend veto), landed together through #91 - 2026-11-18

- **PR/status:** SAM-BIM/SAM_OCCT#91 was merged into `sow/2026-Q4` as `82874e9cfb786560526cdd86aa449edf3e993746`. Its parents are the base `83143ca` and the approved head `b4fe35c5f1e19474aa4689310d6eccf41723764c`.
  - Merged with `--merge --match-head-commit`, no auto-merge or bypass, on owner authorisation in chat, at 19:48:50Z.
  - #91 was stacked on #84 (head `a28c8bc`). It was retargeted from `fix/extend3d-no-invented-walls-q4` to `sow/2026-Q4`, so the merge carried exactly both PRs: 26 files, +6738/-44 against `83143ca`. The merge tree equals `b4fe35c`.
  - A base change does not trigger the pull_request checks, so on owner choice #91 was closed and immediately reopened at the same head.
  - GitHub marked #84 merged at 19:48:52Z because its head is an ancestor. Both `a28c8bc` and `b4fe35c` are verified ancestors of `82874e9`.
  - Tested content: `88915e9` (#84) and `69cc255` (#91). The later commits change records only.
  - No GitHub reviews or comments on either PR, codex included, checked immediately before the merge.
  - Records: `documentation/Extend3D-No-Invented-Walls-Q4.md` and `documentation/Clean3D-Bend-Veto-Q4.md`.
- **Completed:**
  - #84: Extend3D, Solve3D and AutoTune3D (which share `ConditionStage`) no longer grow walls through another storey or fill notches.
    - Side coverage from the caps' actual geometry (`PlanIntervals`); levels are coplanar surfaces; coverage is aligned to crossing walls.
    - M1: a wall rests on the caps it already passes. M2: the extension past an intermediate level is clipped as a local cut, keeping continuations and junctions.
    - A failed clip is an Error (`LevelClipFailed`).
    - Shallow-junction rule: a grown end meeting only walls below 5 degrees stops on the junction with no overshoot.
  - #91: Clean3D rule (b) leaves a pair unmoved when the move would rotate the candidate past the arc tolerance and break a finite run-end contact with a third, near-parallel panel (`BendVeto`, `SnappedPanel.RunEndSegments` / `MidplaneWith`). Contact is an exact clip of the end edge: crossings at any angle and redundant collinear vertices give no contact.
  - Grasshopper: no GUID or parameter change. Both PRs use the unreleased minor bumps already on Q4 (Extend3D 0.11.0, Solve3D 0.8.0, AutoTune3D Discover 0.5.0, Legacy 0.2.0, Clean3D 0.7.0).
- **Validation:**
  - Hosted on the approved head `b4fe35c` as pull_request checks against Q4 (`refs/pull/91/merge`; SAM and SAM_Solver cloned at `sow/2026-Q4` = `aa1cb777` / `fd63b467`):
    - Build (Windows) [`44383074563`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/44383074563) passed: unit 1467/1467, integration 31 passed / 483 skipped (native tests skip on the runner).
    - SPDX [`44383074637`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/44383074637) passed.
    - Earlier: #84 `a28c8bc` Build `43937563614`, and #91 dispatch Build `44376095551`.
  - Local at `69cc255`, frozen native `438089F8` / TKBO `1FA732FE`, pins checked, APPDATA redirected, `%APPDATA%\SAM` unchanged:
    - Unit 1467/1467 and GH 43/43 (towers pins 24/27).
    - Native: 24 failed / 488 passed / 2 not executed. All 513 #84 tests have the same outcome and message as on #84; the only new test passes.
  - #84 at `88915e9` vs plain Q4: no test goes Passed -> Failed; WorkflowParity Revit-home goes Failed -> Passed.
  - Softhouse, both face orders: ground floors A / B / C closed and separate at 207.295 / 207.519 / 208.048 m3 (identical on F and R); D is 216.913 F / 217.02 R.
    - Gates (evidence only): F G1 47/47, G2 48/48, G3a 18/18; R G1 45/47, G2 46/48, G3a 16/18.
    - Dining 4 A107 is in the closed house-A cell with its Air partners.
    - The shallow rule fires once per order.
  - Independent read-only review 2026-11-18 (this session): ACCEPT at `b4fe35c` into `83143ca`. It covers `bd198ee` and `69cc255`. Machine-local copy: `C:\Users\michal\.claude\plans\pasted-content-id-2b9e-act-as-staged-pnueli.md`.
  - Evidence: `SAM_daily/2026-10-25-Softthouse/handover/evidence/2026-11-16-pr84-q4-remeasure/` and `2026-11-19-bend-veto-impl/r4/` (machine-local).
- **Decisions / accepted (owner, 2026-11-18):** residuals R1-R9 of the review are accepted.
  - R1: the slab openings lost Clean3D -> Extend3D (16 -> 0) are inherited from Q4 (SAM `Offset`) and remain a separate task. Draft #90 is not mergeable as is.
  - R2: the 24 inherited native / golden failures, no re-pin (towers managed pin 21: Q4 23, here 22).
  - R3: the presentation-dependent naked-edge measure is a separate solver/native task.
  - R4: gates G1/G2/G3a are evidence only; G4 is UNVERIFIED; G5 is an inherited failure.
  - R5: losses on reversed face order (R) only. Carpark 2 C109 / Bed 4 C203: SAM `#85` drop. House D first floor (Kitchen 1 z3.5 / Circulation 9 D206): SAM `#370` extraction, exposed by #84's no-fill rule.
  - R6: the 5-degree shallow-junction limit is provisional.
  - R7: a refused veto move leaves no diagnostic (as the #89 S1 precedent).
  - R8: veto limits are the 1 µm contact band, recessed run ends not checked, and a deliberate 0.5 degree splay still straightened.
  - R9: record gaps, covered here.
  - Kink-rule decisions: D1 (frame) is superseded, because the veto uses #87's wall frame and the uncommitted kink rule is retired. D2 (delivery) was resolved as a separate PR landed with #84. D6 (A107) is accepted per the 2026-11-02 trace.
- **Unresolved / limits:**
  - Softhouse space counts are not reconciled cell by cell for the veto (F 58 -> 59, R 56 -> 57, although the A-C split adds 2 cells); the frozen-identity diff is A107 only.
  - The #370 strip control was run on #84 R only.
  - Native evidence is local only.
  - Grasshopper must be redeployed coherently (`BuildAlls_v5.bat`) for users to get the change.
- **Cleanup:** remote `fix/extend3d-no-invented-walls-q4` (`a28c8bc`) and `fix/clean3d-bend-veto-q4` (`b4fe35c`) were deleted with leases, after checking that each was merged, unprotected and used by no open PR. The local branches are kept because worktrees `SAM_OCCT-wt-extend3d` and `SAM_OCCT-wt-bend-veto` use them.
- **Next step:** redeploy Grasshopper with `BuildAlls_v5.bat`. Then the separate tasks: Extend3D slab openings (with the Clean3D gap and Air-boundary support), SAM `#85` / `#370` extraction (R-only), the solver naked-edge measure, and the bend-veto refusal diagnostic if the owner wants it.

## Q4 closeout: SAM_OCCT#89 (Clean3D contact-aware void guard, consumer of SAM#230) - 2026-11-16

- **PR/status:** SAM-BIM/SAM_OCCT#89 merged into `sow/2026-Q4` as `277918b61965831e687be0400b878292a2812755` (parents base `e654095` and approved head `caba9654f6bec68b89733d0ebd6c6bb048033191`) with `--merge --match-head-commit`, no auto-merge or bypass, on owner authorisation in chat, at 16:53:50Z. 7 commits, 12 files, +1670/-9 against `e654095`. No GitHub reviews or comments (codex included, checked immediately before the merge). Tested code/tests `5faac61`; `83184b4` is the record only; `caba965` is an empty commit (GitHub skips runs when the head commit message contains the skip-ci marker anywhere, and `83184b4` mentioned it as a negation, so its runs did not start). Record `documentation/Clean3D-ContactVoidGuard-Q4.md`. Producer SAM-BIM/SAM#230 had merged earlier as `3a029e37` (2026-11-04); SAM `sow/2026-Q4` was `aa1cb777`.
- **Completed:** Stage A releases its 0.3 m opposed-pair void guard only when both panels carry a still-valid `Panel.SourceEvidence` and the clipped common region is proved to be in contact (`ContactVoidGuard`, coverage floor 0.5, certified-thickness gap check, per-vertex thickness gap). Geometry-solver carrier `ContactEvidence` (no `SAM.Analytical` reference); adapter `Modify.ResolveContactEvidences` is the only reader of the record, through `Query.ValidSourceEvidence` and `Query.DefiniteIntersection`; wired into Clean3D, Extend3D, Solve3D, OpenPanels3D and analytical AutoTune3D; `SnappedPanel.LiveContactEvidence` lifetime (plane unmoved, one source, no in-plane rewrite). Without valid records on both panels behaviour is unchanged. Independent review (2026-11-16, fresh read-only reviewer) found one blocker, fixed in `5faac61`: `FromFrame` dropped the second panel's record openings, so a one-sided opening could release a pair and `Releases(a,b)` differed from `Releases(b,a)`; 4 new tests fail before the fix.
- **Validation:** hosted on the approved head `caba965` as pull_request checks: Build (Windows) [`43911069692`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/43911069692) success (SAM and SAM_Solver cloned at `sow/2026-Q4`; unit 1207/1207, integration 31 passed / 474 skipped, no native on the runner) and SPDX [`43911069727`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/43911069727) success; earlier runs `41794950301` (attempt 2) / `41794950328` at `b85825e`. Local at `5faac61`, merged SAM `aa1cb777` fully built in isolation (APPDATA redirected, `%APPDATA%\SAM` hashes unchanged), SAM_Solver `fd63b467`, frozen native `438089F8` / TKBO `1FA732FE` (hash checked before and after): unit 1207/1207 (1140 base, 67 new), GH 38/38, native integration 25 failed / 478 passed / 2 not executed, per-test identical to baseline `e654095` (`trxcmp.sh`); Softhouse R (`REVFACES=1`) 71 spaces / 395 panels / 46 good, D203 closed 13 faces 43.677 m3, D303 GOOD 44.887 m3, F 72 / 397 / 48, `good.tsv`/`v2_spaces.tsv`/`v2_rooms.tsv` byte-identical to the 2026-11-04 runs. Mutation matrix 16/16 killed (on `06743da`). Evidence machine-local: `SAM_daily/2026-10-25-Softthouse/handover/evidence/2026-11-16-contact-guard-merged-sam/` and `2026-11-04-contact-guard-chains/`.
- **Decisions / accepted:** owner chose to fix B1 with tests and to skip S1 (a release emits no diagnostic of its own; the weighted-snap `CleanRecord` is the trace). S2 accepted and documented: if the opposed site releases a pair and the weighted site refuses it, the `RejectedCollapse` Info is lost, geometry unchanged. No Grasshopper file changed; the PR shares the unreleased minor bumps already on `sow/2026-Q4` from #85 (Clean3D 0.7.0, Extend3D 0.11.0, Solve3D 0.8.0, AutoTune3DDiscover 0.5.0, AutoTune3DLegacy 0.2.0); SAM_Deploy latest release `v20261006.1` (2026-10-06) predates #85, so no further bump. #84 and #89 trial-merged cleanly (2026-11-16).
- **Unresolved / limits:** no native test of `AutoTune3D` with records; record-validation cost not measured on large models; same-facing asymmetry remains; `ParameterDiscoverySolver` ignores records; reviewer-noted test gaps (Solve3D/Extend3D/AutoTune wiring, third partner after a midpoint move, cap/roof pair) not added; the version-test comments do not name #89 (owner call). The deployed Grasshopper must be redeployed coherently (`BuildAlls_v5.bat`) for the change to reach users; evidence under `SAM_daily` and `_contact_guard_build` is machine-local.
- **Cleanup:** remote `fix/clean3d-contact-void-guard-q4` (`caba965`) deleted with a lease after the merged/unprotected/no-open-PR checks (the only open PR is #84); local branch kept because worktree `_contact_guard_build\SAM_OCCT` uses it.
- **Next step:** redeploy Grasshopper with `BuildAlls_v5.bat`; then SAM_OCCT#84 (Extend3D) Part B of `PLAN_2026-11-16-complete-SAM_OCCT-pr89-pr84.md` once the owner answers D1 to D7 (merge #84 with `sow/2026-Q4` first; trial merge with this change was clean; re-measure D203 on R, expected to close).

## Q4 closeout: SAM_OCCT#87 + #88 (wall-run face-order correction and coplanar post-merge guard, landed together through #88) - 2026-11-03

- **PR/status:** SAM-BIM/SAM_OCCT#88 merged into `sow/2026-Q4` as `ef484f84cc211778e2cc3215a4fe16b50c8bebab` (parents base `f007824` and approved head `37a50db559ed219db3fd6bfa69129d793ece4096`) with `--merge --match-head-commit`, no auto-merge or bypass, on owner authorisation in chat, at 18:05:47Z. #88 was stacked on #87 (head `560d422`) and retargeted from `val/face-order-standalone-q4` to `sow/2026-Q4` (tip `f007824` = merge base) so the merge carried exactly both PRs: 19 commits, 15 files, +2810/-30 against `f007824`. #87 was marked merged by GitHub at 18:05:50Z because its head is an ancestor of the merge commit; it was not merged separately. No GitHub reviews or comments on either PR (codex included). Tested code/tests `efdba56`; `5a346ee` and `37a50db` change the record only. Records `documentation/Wall-Run-Face-Order-Abut-Q4.md` and `documentation/Post-Merge-Guard-Q4.md`.
- **Completed:** #87: wall run and height in `AbutsColinearWithin` independent of face vertex order and measured along the solver's model-up axis, pre-PR public signatures kept as forwarding overloads (`SnappedPanel`, `SnapStage`, `Panel3DSnapSolver`), `WallRunFrameTests`, Face3D-home parity requires a measured closure. Order-dependent answers: abut 92 of 110 and kink 11 of 15 changed with presentation before, 0 after. #88: `PostMergeGuard` (public `CellSignature`, `PostMergeGuardOutcome`) keeps the native coplanar post-merge only if the merged faces still decode to every non-sliver MakerVolume cell, else reverts merge groups (lineage, widened, all), order-preserving, shared inputs restored once; a failed verification build (null shells with `NativeAvailable` true) restores the pre-merge faces with one `RejectedMerge` Warning (new `DiagnosticCode`, appended); `ResolveStage.TryComposePostMerge` composes the hop without kernel history. Native and `MergeCoplanarFace3Ds` unchanged. `two-level-tilted` (forced managed): bucket 0 27 cells / 4 naked -> 29 / 0 (both north rooms 161.96 and 83.92 m3 kept); bucket 0.21 27 -> 29 (120.97 and 162.23 m3 stay separate, no 283.20 m3 cell). The other fixtures and Softhouse F 48/70, R 45/70 good are unchanged by the guard. One existing test re-pointed: the tilted refusal pin now lives on `AdjacencyCluster-home.sam`; the tilted Spaces test asserts non-null and no `SpacesRefused` only (no space-count pin).
- **Validation:** hosted on the approved head `37a50db` as pull_request checks: Build (Windows) [`41687406718`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/41687406718) success (SAM and SAM_Solver cloned at `sow/2026-Q4`; unit 1140/1140, integration 31 passed / 474 skipped, no native on the runner) and SPDX [`41687406869`](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/41687406869) success; earlier dispatch run `41635042320` at `560d422`. Local, frozen native `438089F8` (hash checked before and after each run, APPDATA redirected, SAM `7c4591cd`, SAM_Solver `fd63b467`): unit 1140/1140 at `efdba56` (1133 at `b5fd1d6` with 27 new guard tests, 7 more added by the review revisions; a two-part mutation fails 4 of the first 27); focused native integration 10/10 (both buckets through public `Solve3D`, diagnostics, four control fixtures, tilted Spaces, AdjacencyCluster-home refusal); GH 38/38 at `b5fd1d6`; full native integration at `efdba56`: 25 failed / 478 passed / 2 not executed (505) versus Q4 `f007824` 25 / 469 / 2 (496), the 25 failing names and 2 not-executed names identical (saved comparison `build/pr88-native-efdba56-20261103-172554/q4-comparison.txt`, machine-local; hosted checks cannot run the native tests). Evidence machine-local: `SAM_daily/2026-10-25-Softthouse/handover/evidence/2026-11-03-post-merge-guard/`, `...-capture-f007824-vs-560d422/`, `...2026-11-02-faceorder-standalone/`.
- **Decisions / accepted:** owner disposition of the 25 baseline failures: no repin, no golden or baseline change. 22 inherited unchanged from Q4 (GoldenMaster 6, NineSpaceWallCapture rigid motion 6, Extend3DPlaneTarget 4, WorkflowParity 4, Extend3DRegression PR49-Test2 1, CreateSpaces tilted raw path 1); the nine-space invariance assertions are untouched and fail identically to Q4. 3 moved measurements accepted: managed golden two-level-tilted (pin 15 cells / 32 naked; Q4 13 cells, now 15 cells / 0 naked), 021 golden two-level-tilted (pin 9; Q4 16, now 19), PR61 Face3D-home parity (pin 19; Q4 15, now 20, from #87). Softhouse D203 (Bed 2 1OG) accepted as a known limitation and deferred: as-stored result closed at 43.68 m3; with reversed faces the Q4 base closed a different shape at 42.22 m3 through compensating merges while #87 leaves it open; follow up separately on the remaining face-order dependence in Clean3D.
- **Unresolved / limits:** the raw-first post-merge (`TryRawResolve`) is unguarded (no loss observed); at bucket 0.21 the repair reverts 12 of 16 merge groups (506 panels vs 474); cell-match tolerances validated on this repository's fixtures only, no ground-truth room set for `two-level-tilted`; `CellClassifier` (Create.Spaces) marks real rooms Exterior on the guarded tilted result (84.9, 161.96, 84, 120.97, 162.23 m3), so the tilted space count is not trustworthy and is not pinned (separate follow-up, out of scope here); #87 removed the WorkflowParity spaces-count-match assertion (recorded in its record); unit test `Panel3DSnapSolverTests.Extend_LevelCeilingVsPitchedRoof_RoutesScalarVsPlaneOps` failed once under parallel execution (static `SnappedPanel.PlaneOpsExtendCount`), passes alone and on rerun. Do not build the Grasshopper test project after restoring the frozen native (it overwrites `build\SAM.Occt.Native.dll`).
- **Cleanup:** remote `fix/post-merge-guard-q4` (`37a50db`) and `val/face-order-standalone-q4` (`560d422`) deleted with leases after the merged/unprotected/no-open-PR checks (the only open PR is #84, head `fix/extend3d-no-invented-walls-q4`); local branches kept because worktrees `SAM_OCCT-wt-postmerge-guard` and `SAM_OCCT-wt-faceorder-standalone` use them.
- **Next step:** separate tasks, not started: re-measure SAM_OCCT#84 against the merged base (it takes this change by merging `sow/2026-Q4`); the `CellClassifier` follow-up; the Clean3D face-order follow-up for D203.

## Q4 closeout: SAM_OCCT#86 (coplanar-merge guard tests independent of SAM's hole-loop defect) - 2026-10-27

- **PR/status:** SAM-BIM/SAM_OCCT#86 merged into `sow/2026-Q4` as `0bb824693971c84b0e200019996bc91416acf9ba` (parents base `1e39868b`, approved head `db163d8c5873d51ed1f56bcb8b3edcc7d9a1a5dc`) with `--merge --match-head-commit`, no auto-merge or bypass, on owner authorisation, **before** its SAM companion SAM#227 (merged next as SAM `7b1ce8a3`). Tested content `3730224`; the head adds the record only. No GitHub reviews or comments, codex included. Record `documentation/Coplanar-Merge-Guard-SAM-Independent-Q4.md`.
- **Completed:** `SnapStage.Clean` public overload forwards to a new internal overload taking the step-3 coplanar union (null = `Spatial.Query.Union`, same call; test seam only, no static state, no public API or behaviour change). The #85 seed-400 Clean/Clean3D tests keep geometry/coverage/source-map assertions valid on both SAM versions; recovery, attribution and the `CoplanarMergeRecovered` Warning are pinned by an injected deterministic loss; detail-level filtering through Clean3D's own formatter. No GH version change. Disclosed: Clean3D-specific Warning wiring is no longer exercised with this Warning.
- **Validation:** local, frozen SAM `91f25290` vs only SAM.Geometry corrected: unit 1055/1055 both (unchanged Q4 suite on corrected SAM 1049/1052, the three #85 rows at their Warning assertion only); native integration 469/25/2 with all 496 outcomes/messages identical between SAM versions and equal to the #85 set; GH 38/38 both; mutations (guard removed, Warning->Info) caught. Hosted at `db163d8`: Build `40552639610`, SPDX `40552639566` green. Downstream after both merges: `sow/2026-Q4` Build `40564601100` (cloned SAM `sow/2026-Q4` at 18:57:06Z, after SAM#227 merged at 18:56:56Z) unit 1055/1055, integration 31 passed / 465 skipped (no native on hosted) - success; rerun attempt 2 (cloned SAM `sow/2026-Q4` at 19:02:08Z, i.e. `7b1ce8a3` or its docs-only closeout `9d8961ec`, same product tree) unit 1055/1055, integration 31/465 skipped - success. The CI log names the branch only, not the SHA. Evidence machine-local: `SAM_daily/2026-10-25-Softthouse/handover/evidence/2026-10-27-sam-root-face2d-loop/`.
- **Unresolved / limits:** #85's guard stays as defence and diagnostic. Full Softhouse acceptance not met (R 44/48). OCCT/AdjacencyCluster output depends on panel order (shown in the SAM#227 closeout; #84 free-edge design task).
- **Cleanup:** remote `test/coplanar-merge-guard-sam-independent-q4` deleted with a lease on `db163d8c` after merged/unprotected/no-open-PR checks; local branch kept because worktree `SAM_OCCT-wt-merge-guard-sam-independent` uses it.
- **Next step:** SAM_OCCT#84 takes this change by merging `sow/2026-Q4` (owner-requested, same day); then #84's remaining acceptance blockers.

## Q4 closeout: SAM_OCCT#85 (Clean3D coplanar-merge coverage guard) - 2026-10-27

- **PR/status:** SAM-BIM/SAM_OCCT#85 merged into `sow/2026-Q4` as `daa6f183fc7d45e06059aeb57562f1e022ac0556` (parents base `22e4fd01`, approved head `6220f98bba563b3c167bdaf652aa89bc5d96eef8`) with `--merge --match-head-commit`, no auto-merge or bypass, on owner authorisation in chat after the independent revision review (Accept, `REVIEW-REV1.md`, machine-local). Tested code `6f781e3` (revision 1); the head adds the record only.
- **Completed:** `SnapStage.Clean` step 3a recovers post-snap panels the coplanar union lost (SAM's 2-point sliver-hole loop invalidated the merged face): coverage by the union's own plane identity and tolerance; re-merge removing only inner loops with fewer than 3 points, else unmerged; one `CoplanarMergeRecovered` Warning per group (new enum member, appended). Grasshopper minor bumps (GH-F2/H2, GUIDs/parameters unchanged): Clean3D 0.7.0, Extend3D 0.11.0, Solve3D 0.8.0, AutoTune3D Discover 0.5.0, Legacy 0.2.0. Record `documentation/Clean3D-Merge-Coverage-Guard-Q4.md`. Merge diff: 12 files, +768/-9.
- **Validation:** hosted at `6220f98`: Build (Windows) `40531058813` and SPDX `40531058888` success (native tests skip on hosted CI). Local (isolated build, SAM `91f25290`): unit 1052/1052; GH 38/38 (towers pins 24/27); native integration identical to base and to the #83 baseline set (469/25/2 with SAM resources visible); mutations caught. Softhouse (no kink): F room tables byte-identical with/without the guard on base and #84; R with #84 + guard 0 -> 59 spaces, 45 good, 44/48, one Warning at 6.475 m. `%APPDATA%\SAM` unchanged. Evidence machine-local: `SAM_daily/2026-10-25-Softthouse/handover/evidence/2026-10-27-clean3d-merge-guard/`.
- **Unresolved / limits:** full Softhouse acceptance is separate (R 44 vs F 47 of 48 from upstream `PanelsBySolid` face order). SAM root fix (`LinearRing.ToSAM`, `Face2D.Create`, `Spatial.Query.Union`; same exposure in `PanelsBySolids`) is a separate SAM PR, owner decision. #84 shares the Extend3D/Solve3D/AutoTune3D version targets: when it merges, keep the shared versions and resolve the comment-only conflict in `GHComponentContractTests.cs` / `DiagnosticsContractTests.cs` (record, "Coordination with #84"); bump again only if a release deployed these versions first.
- **Cleanup:** remote `fix/clean3d-merge-coverage-guard-q4` deleted with a lease on `6220f98b` after the merged/unprotected/no-open-PR checks; local branch kept because worktree `SAM_OCCT-wt-clean3d-merge-guard` uses it.
- **Next step:** continue #84 (rebase/merge onto `daa6f183` with the version-pin resolution above); owner decision on the SAM root fix.

## Q4 closeout: SAM_OCCT#83 (chain degenerate robustness) - 2026-10-25

- **PR/status:** SAM-BIM/SAM_OCCT#83 merged into `sow/2026-Q4` as `9794a52fbf7c306ed20b9443a013adc6a7ea7856` (parents base `ac9bbc98`, approved head `49e6cf9af03a049d6528b16c1bfe82a0e3989b2b`) with `--merge --match-head-commit`, no auto-merge or bypass, after owner authorisation in chat and the SAM merges #220/#222/#221 (SAM Q4 tip `945eea51`).
- **Completed:** `AdjacencyCluster.cs` and `SnapStage.cs` degenerate-geometry robustness (mean-width test, length vs distance tolerance), with `FaceOffsetLocationTests.cs`, `SnapStageTests.cs` and record `documentation/OCCT-Chain-Degenerate-Robustness-Q4.md`. Merge diff against base: 5 files, +321/-4.
- **Validation:** final-head Build run `40223907896` was re-run (attempt 2) after the SAM merges: success; SAM and SAM_Solver cloned at `sow/2026-Q4` (SAM tip `945eea51`, SAM_Solver tip `fd63b467`); unit 1038/1038, integration 31 passed/465 skipped (native tests skip on hosted CI - this is not a native full-suite pass). Post-merge Q4 Build `40226066541` on `9794a52f` success. Saved native run (reviewer-compared): 469 passed/25 failed/2 not executed, all 27 non-passing names/outcomes/messages match the baseline. Independent reviewer: OCCT unit 1038/1038. No engine, simulation, deployment, native rebuild or fixture/golden/tolerance change.
- **Unresolved / limits:** the record's older Fix paragraph still describes the superseded area guard (later Review correction section is current); not changed here. Native baseline failures and the Softhouse limits (ownership miss, two missing relations, six not-enclosed cells) remain; no full Softhouse/simulation acceptance is claimed.
- **Cleanup:** remote `fix/occt-chain-degenerate-robustness-q4` deleted with a lease on `49e6cf9a` after the merged/unprotected/no-open-PR checks; local branch kept because worktree `SAM_OCCT-wt-clean3d-degenerate` uses it.
- **Next step:** owner decision on the next Softhouse step (open-plan virtual boundaries).

## Q4 towers residual closure, CreateShells sew guard (+ nine-space / North0) closeout - 2026-10-23

- **PR**: SAM-BIM/SAM_OCCT#82 -> `sow/2026-Q4`, **merged 2026-10-23**, merge commit `e5efa67946e2384b5da8fca1b967ce48b6a7e42e`.
  - Parents: base `819962df361fb7037a5ef762330ed196357f938c` and the final head.
  - Pinned to final PR head `f9f9547118392660f6cee158a301ff88991426d3` (`--match-head-commit`, merge commit).
  - The branch was not based on the Q4 tip: merge-base `3523ed2`, 15 ahead / 4 behind. The 4 Q4-only commits were
    #81 records only. Clean merge; not rebased.
- **Status**: complete.
  - Merge authorised by the owner in chat after independent reviews (towers managed-path revision: accept;
    CreateShells: wording revision, then accept).
  - `sow/2026-Q4` has no branch protection or required reviews; none bypassed. The PR had no submitted reviews and no
    review or bot comments.
- **Work** (three streams; first publication of the two inherited ones):
  - **Towers rule E** (`ResidualContactClosure`, `0dac3f4`/`119eae0`): recovers the middle towers room (119.364 m³)
    on the one-step, untilted, uniform Extend3D path, and in the forced-managed adopted complex (113.717 / 119.364 m³
    at bucketBetweenLevels 0 / 0.21). Fails closed on every ambiguous case; directional, two-step and tilted paths
    unchanged. Managed-path tests (`9441a07`, byte-identical to the reviewed diff `4d7ad14a...`). Record
    `documentation/Towers-Residual-Closure-Q4.md`.
  - **`SAMOCCT.CreateShells` sew guard** (`804ead6`, version 0.3.1 -> 0.4.0): `ValidateSewCoverage = true` when
    `sewBeforeBuild_` is true. Before, on the forced-managed towers outputs, the component lost the west room (20 of
    24 shells) and five cells at 0.21 (22 of 27), reported as success; now it matches the guarded reference. GUID and
    parameters unchanged; the tooltip states every guard outcome. Record `documentation/CreateShells-Sew-Guard-Q4.md`.
  - **Inherited, first published here:** nine-space wall-capture acceptance test (`ef9bf81`..`4d77ef4`, record
    `Nine-Space-Wall-Capture-Q4.md`); North0 consolidation follow (`ff71a70`..`2a09f69`, production change in
    `Panel3DSnapSolver.ConsolidateWallStacks` and `SnappedPanel.MoveBoundaryRun`, record
    `North0-Consolidation-Follow-Q4.md`).
- **Files changed** (24): Solver `Panel3DSnapSolver.cs`, `ResidualContactClosure.cs` (new), `SnapStage.cs`,
  `SnappedPanel.cs`, `ConditionStage.cs`; Grasshopper `SAMOCCTCreateShells.cs`; unit tests
  `ResidualContactClosureTests.cs`, `ConsolidateWallStacksTests.cs` (new); integration tests (towers residual, nine-space,
  North0 new; PR61 towers, bucket-lever, workflow-parity pins reconciled by measurement); Grasshopper tests
  `CreateShellsSewGuardComponentTests.cs`, `NativeRuntime.cs` (new), `GrasshopperTestAssembly.cs`,
  `DiagnosticsContractTests.cs`, csproj; `TESTING.md`; four records. No SAM, SAM_Solver, native, fixture, golden,
  tolerance or CI change.
- **SHAs**: rule-E production content tested `119eae0fd695a84e310b43fd66fbdde2d6a098b4`. Final tested content
  `804ead6`, i.e. `229f971` + both reviewed diffs. `f9f9547` is records-only.
- **Hosted evidence (managed code only)**:
  - Final head `f9f9547`, checked-out merge ref `76d6e53`: Build (Windows) run `40005815034` succeeded, with unit
    1032 / 0 / 0 and integration 31 passed / 465 skipped (no native on the runner); the Grasshopper test project
    compiled but is not run by CI. SPDX run `40005814882` succeeded.
  - Post-merge Build (Windows) run `40006919879` on `e5efa67`: still in progress when this closeout was written;
    its result is not recorded here.
- **Local evidence (machine-local; frozen native SAM.Occt.Native 438089F8..., TKBO 1FA732FE..., ABI 4)**:
  - unit 1032 / 0;
  - full native 496 = 469 passed / 25 failed / 2 not executed, with non-passing names and messages identical to
    the reviewed managed-path run;
  - `SAM.OCCT.GrasshopperTests` 33 / 33, and 30 / 3 with the component change reverted (the intended failures);
  - nine-space owner exports identical to `791bcaa`;
  - builds at baseline warning counts.
  - Evidence: `SAM-BIM/.evidence-towers-managed-tests-20261023/`, `SAM-BIM/.createshells-sew-guard-20261023/`, and
    the review folders named in the records.
- **Remaining failures and limits**:
  - 25 native failures (19 historical + 6 rigid-motion). Among them the two already-failing towers golden masters
    (`Solve3D_ManagedPath`, `..._021`) changed message: they measure an unguarded sew recount (now 23 vs 21
    expected, 27 vs 25) and were left failing, not re-pinned; their disposition is open. 2 not-executed
    (unchanged).
  - `Create.Spaces` still refuses the default forced-managed towers result (13 naked edges).
  - Two neighbouring managed cells per chain are re-faced (boundaries preserved).
  - Only towers fires rule E in the suite; two-step and tilted chains keep the leak by design.
  - Sew guard: explicit sewing is guarded in both Grasshopper components. A valid but suspect sew build may be kept
    with a Warning and `Successful` true. Still unchecked: the automatic sew retry with sewing off, the golden
    recount, and API callers without `ValidateSewCoverage`.
  - The Grasshopper test project is not in CI. The guard's no-valid-replacement branch has no component fixture.
- **Cleanup**: remote `fix/towers-residual-closure-q4` deleted after confirming head `f9f9547`, fully merged, no
  open PR, unprotected. Kept, because each is checked out in a worktree (worktrees are never removed automatically),
  though fully merged:
  - local `fix/towers-residual-closure-q4` (`SAM_OCCT-wt-towers-residual-closure`);
  - local `fix/north0-consolidation-follow-q4` (`SAM_OCCT-wt-north0-consolidation-follow`);
  - local `test/nine-space-wall-capture-q4` (`SAM_OCCT-wt-nine-space-wall-capture`).

  The last two were never pushed. Scratch folder `SAM-BIM/SAM_OCCT-base-229f971-ghcheck` (an archive copy) can be
  deleted.
- **Next step**: owner disposition of the two towers golden masters; optionally a separate task for the remaining
  unguarded sew paths. Removing the three merged worktrees and their local branches is a separate cleanup decision.

## Q4 sew guard against invalid cells (Scope 1) closeout - 2026-10-23

- **PR**: SAM-BIM/SAM_OCCT#81 -> `sow/2026-Q4`, **merged 2026-10-23**, merge commit `a6ed4a9569280dd4d0e0162090c06c859a5bcaca` (parents `dc871f7e6ee7d0e53adb826a2b597645e2eab4cb` and the final head), pinned to final PR head `6c259cd788ece4fc476125ad586bb5e38ebaf5ba` (`--match-head-commit`, merge commit). The merge tree equals the head tree `de4ca310...`. Base before merge `dc871f7`.
- **Status**: complete. Merge authorised by the owner in chat, with the policy acceptances below. `sow/2026-Q4` has no branch protection, rules or required reviews; none bypassed; the PR had no submitted reviews. Branch `fix/sew-guard-invalid-cells-q4` (remote and local) and its worktree `SAM_OCCT-wt-sew-guard` were deliberately kept for the follow-up dependency task, not cleaned up.
- **Work**: the sew path rejects invalid (duplicate / overlapping) cells, with one overlap criterion everywhere: two cells overlap iff their common region holds a ball of diameter greater than the glue band `b = max(Tolerance, FuzzyTolerance)`. `CommonVolume` no longer accepts disappearance at the coarse fuzzy tolerance as a seam; undecided pieces go through the bounded glue-band proof `OcctGlueBandProof.cs` (internal). Duplicate and partial-overlap builds fail closed (`SAM_OCCT_SEW_BUILD_INVALID` Warning + `SAM_OCCT_BUILD_REJECTED` Error); a 0.5 mm seam is accepted at 0 and 45 degrees. New codes `SAM_OCCT_SEW_BUILD_INVALID`, `SAM_OCCT_BUILD_REJECTED`, `SAM_OCCT_SEW_VOLUME_CONFLICT`. `ValidateSewCoverage` stays opt-in. Full record: `documentation/Sew-Guard-Invalid-Cells-Q4.md`.
- **Files changed**: `SAM.Geometry.OCCT/Native/OcctCellComplexBuilder.cs`, `OcctGlueBandProof.cs` (new), `OcctUnderSplitGuard.cs`, `Properties/AssemblyInfo.cs`; `Testing/SAM.OCCT.UnitTests/OcctGlueBandProofTests.cs` (new), `SewInvalidCellGuardTests.cs` (new); `Testing/SAM.OCCT.IntegrationTests/SewGuardInvalidCellIntegrationTests.cs` (new), its `.csproj` and two fixtures under `Fixtures/Revit-Reconstruction/`; `TESTING.md`; the record. No SAM or SAM_Solver change.
- **SHAs**: tested production content `a135c5f4a6e25dd1c40a11a4881219c1271bc4a3`. `3523ed264438f9fc7f1dd7a9eb5ee90c71ca8ee2` (record + TESTING.md; carried a CI-skip marker, so no checks) -> `0718dbcf58cc196f1bd71b30a3ca689b8af3e7ea` (empty commit, tree `2cd205d9...` identical to `3523ed2`, raised the first hosted checks) -> `6c259cd` (record-only; production, test and workflow content identical to `0718dbc`).
- **Hosted evidence (GitHub, managed code only)**: on `0718dbc` Build (Windows) run `39920956168` and SPDX run `39920956200` succeeded; on the final head `6c259cd` Build (Windows) run `39923098244` (checked-out merge ref `c2278c2`) and SPDX run `39923098066` succeeded; post-merge Build (Windows) run `39928341148` succeeded on `a6ed4a95`. Unit 975 passed / 0 failed / 0 skipped, including 275 managed guard and proof cases. Integration 31 passed / 0 failed / **422 skipped** because the native library is unavailable on the runner (`SAM_OCCT_SKIP_NATIVE_BUILD=true`), including all 171 native guard cases. H12 provenance assertion passed. Dependencies cloned at `sow/2026-Q4` (logs show the branch, not SHAs); inferred tips SAM `0168d03f7e9e56775868aecaca73d8224a2034c5`, SAM_Solver `fd63b4670cd4baeb20a74312aacc17eb177ecc18`.
- **Local evidence (machine-local, not committed; native frozen copy SAM.Occt.Native.dll 438089F8..., TKBO.dll 1FA732FE...)** at `a135c5f`: unit 975 passed; focused native (`SewGuardInvalidCell`, `HouseUnderSplit`, `HouseAirAndAttic`) 187 passed; saved full native 432 passed / 19 failed / 2 skipped; 96 of 96 guarded builds on the six real fixed panel sets give identical outcomes. No new native execution was done for the merge, and no green full-native claim is made. Local validation used SAM `ba686d24`, hosted used the `sow/2026-Q4` tip above. Evidence folders: `SAM-BIM/.review-sew-guard-q4-20261022/` (see the record, "Machine-local evidence").
- **Remaining historical failures and skips**: 19 native integration failures, identical by name and message to base `dc871f7` and earlier saved runs (solver golden and parity tests; none sets `ValidateSewCoverage`); 2 skips (the large-panel sew-guard skip and the inverse-gated native-missing test). Not fixed here; separate follow-up.
- **Owner decisions (2026-10-23, accepted in the merge authorisation, recorded in the PR description)**: (1) the ball-diameter overlap semantics, including the strict L-seam behaviour (L-shaped intersections 0.86-1 mm wide are overlaps); (2) conservative replacement/rejection for undecidable geometry (exhausted 20,000-box proof budget, unusable geometry, inadequate closure) and the disclosed runtime (+2 % to +60 % on the recorded sets for guarded calls; a spent budget 0.6-1.5 s on synthetic pieces); (3) reliance on the fine kernel (fuzzy b/10) finding and locating the relevant common pieces. **Unchanged:** the #76 closure policy (closure band). The record file in the repo still lists these as open decisions; this entry and the PR description supersede that wording.
- **Limits accepted with the merge**: the proof is a bounded numerical routine, not a certification; it never ran on the six real sets (synthetic evidence only), so a real piece too complex for the budget fails closed; rotation invariance for hole-bearing shells is not established; 4 of 80 guarded builds on fixed sets still under-split versus the direct decomposition and are flagged `SAM_OCCT_BUILD_UNRELIABLE`; `OcctGlueBandProof.cs` is 1,122 lines.
- **Not done / not authorised**: restoring the two damaged machine-local files `02_July_Solve3D-output_105-panels.sam` and `03_Current_Solve3D-output_131-panels.sam` in `.review-occt-integration19-20261022/sam-models/` (separate task; reconstructions are staged and are not byte-identical); no deployment; no native rebuild; nothing changed in the North0 or nine-space work.
- **Separate follow-up (North0 / motion)**: local-only branches `fix/north0-consolidation-follow-q4` (head `2a09f69d0e3798dfb1369033cf06282d59b16a26`, worktree `SAM_OCCT-wt-north0-consolidation-follow`) and `test/nine-space-wall-capture-q4` (head `4d77ef415074793fc5f2ef484d5edbad1421ddda`, worktree `SAM_OCCT-wt-nine-space-wall-capture`) are unpublished, unmerged and untouched. Recorded state there: 25 failures = 19 historical + 6 motion. To preserve (owner's wording): the owner-approved 0.55 and the unchanged 0.45 / nine rooms at 0.55 / 0.65.
- **Next step**: separately prepare North0 publication and dependency handling for review (these branches now need to be based on, or reconciled with, the merged `sow/2026-Q4` at `a6ed4a9`), preserving the owner-approved 0.55 and the unchanged 0.45 / nine rooms at 0.55 / 0.65 (owner's wording). Do not start it automatically. Recommended: Sonnet, medium, new session, Plan mode first (publication and rebase decisions), then Build.

## Q4 CLAUDE.md attribution wording closeout - 2026-10-16

- **PR**: SAM-BIM/SAM_OCCT#80 -> `sow/2026-Q4`, **merged 2026-10-16**, merge commit `c8fc4a0896bca0f6b1edfeeaecda3b16322deee1` pinned to approved head `3614b1e4b5e941965b5987df352766118273e847` (`--match-head-commit`).
- **Status**: complete. PR-head build and spdx green on `3614b1e4`; post-merge Build (Windows) run `38888620582` succeeded on `c8fc4a08`. `sow/2026-Q4` has no branch protection or required reviews; none bypassed. No review findings.
- **Work**: `CLAUDE.md` attribution line changed from "Generated by Michal Dengusiak & Claude Code" to the owner-approved "Generated by Michal Dengusiak and CodeClaude" (resolves the conflict noted in the engineering standards rollout, SAM_OCCT#79).
- **Files changed**: `CLAUDE.md` only (one line). No source, tests or build files.
- **Decisions**: `documentation/Agent-Continuity-Pilot-Q4.md` line 154 still contains the old wording; left unchanged as historical evidence. Commit authorship and Co-Authored-By trailers untouched.
- **Cleanup**: remote and local `docs/sam-occt-claude-attribution-q4` deleted after confirming it is fully merged and no open PR uses it.
- **Next step**: none required.

## Q4 engineering standards references closeout - 2026-10-16

- **PR**: SAM-BIM/SAM_OCCT#79 -> `sow/2026-Q4`, **merged 2026-10-16**, merge commit `aa3c7904c2695e7701bc46aa3d9891c1853aac5d` pinned to approved head `e8212bbb17751211d0d9c72a9d5f306a8c1731e0` (`--match-head-commit`). Part of a five-repository rollout (SAM_OCCT#79, SAM_OpenStudio#29, SAM_Tas#102, SAM_Tas_Grasshopper#15, SAM_Psychrometrics#13).
- **Status**: complete. PR-head build and spdx green on `e8212bbb`; post-merge Build (Windows) run `38886631948` succeeded on `aa3c7904`. `sow/2026-Q4` has no branch protection or required reviews; none bypassed. No review findings were posted.
- **Work**: added a concise "Engineering Standards" section to `AGENTS.md` (+10 lines) linking SAM's canonical `docs/DIAGNOSTICS_STANDARD.md` and `docs/GH_COMPONENT_STANDARDS.md` on `sow/2026-Q4` (SAM PR #205) by stable GitHub URL; standards not copied. Diagnostics changes follow the first; Grasshopper changes follow the second where applicable. Existing rules unchanged.
- **Files changed**: `AGENTS.md` only. No source, tests, GH definitions or build files.
- **Validation**: both links return HTTP 200 and both files exist on SAM `sow/2026-Q4` (GitHub API). Diff scope checked as AGENTS.md only; CRLF preserved. Hosted checks as above.
- **Attribution**: owner-approved wording "Generated by Michal Dengusiak and CodeClaude" used in the PR description.
- **Cleanup**: remote and local `docs/sam-occt-engineering-standards-refs` deleted after confirming it was fully merged into `sow/2026-Q4` and no open PR used it.
- **Unresolved**: none. Follow-up for owner decision: SAM_OCCT/CLAUDE.md still says "Generated by Michal Dengusiak & Claude Code", which conflicts with the approved wording; left unchanged, propose a separate docs PR.
- **Next step**: none required.

## Q4 unified Diagnostics phase 3 (OCCT) closeout - 2026-10-15

- **PR**: SAM-BIM/SAM_OCCT#78 -> `sow/2026-Q4`, **merged 2026-10-15**, merge commit `de2744a70bd178d2850bad8bef9f6f646ad447c4`, pinned to approved head `022783aa4861729fee05dbdc55e0218bede6890d` (`--match-head-commit`). Validated code SHA `c50c0b9c143868839b025e2144fbb2a6e0d1983b`; the two commits after it (`1094d6a`, `022783a`) are record-only. Base before merge `46dac7a`. Depends on SAM#201 (`293eb645`) and SAM#202 (`fca3d4d4`); no SAM or SAM_Solver change.
- **Status**: complete. PR-head CI (Build (Windows) 4m39s, spdx) green on `022783a`; post-merge Build (Windows) run `38748494608` succeeded on `de2744a7`. CI builds with `SAM_OCCT_SKIP_NATIVE_BUILD=true`; native behaviour was covered by the owner-machine Windows run below.
- **Work**: structured severity for the OCCT Grasshopper components. New additive `SAM.Core.OCCT` adapters (`DiagnosticRecord`, `DiagnosticMessage`, `ToDiagnosticSeverity`, `ToDiagnostic`, `CreateDiagnosticRecord`, `GetDiagnosticDetail`, `FilterDiagnosticRecords`, `GetDiagnosticMessages`), `SolverDiagnosticExtensions`, `Solve3DReport.DiagnosticRecords` and `SolverReportFormat.FormatDiagnosticRecords`; the linked `Grasshopper/Shared/OcctDiagnosticReporter.cs`. `SAMOCCT.Solve3D` 0.7.1 and `CreateAdjacencyCluster` 0.2.1 gain the hidden optional `diagnosticDetail_` (default Summary); `CreateShells` 0.3.1 maps severity only. Info is log only, Warning is a GH Warning, Error is a GH Error; the hard-coded warning-code list is gone. No geometry, solver or native change; GUIDs, names and parameter order unchanged. Full record: `documentation/Diagnostics-Phase3-OCCT-PR.md` (including the machine-local evidence description).
- **Windows / Rhino 8 acceptance (2026-10-15, same machine, base `46dac7a` vs head, machine-local harness not committed)**: Release build 0 errors both; unit 654/654 -> 700/700; native integration 258 passed / 19 failed / 2 skipped -> 261 / 19 / 2, the same 19 pre-existing failures with identical messages, the 2 skips identical and not counted as passes, the 3 new house tests pass; GH contract tests 15/15 -> 26/26 (needs a dismissed modal dialog, see below); headless Rhino 8 acceptance (NUnit + `Rhino.Testing`) 7/7. Saved `contemporary1/import-test.gh` loads with positions and wires; `SAMCore.Update` 0.2.0 -> 0.2.1 keeps them; the inserted `diagnosticDetail_` survives save and reopen. `Diagnostics` lines at levels 0/1/2: status-40 case 3/6/7 (base 7), success 3/18/21 (base 21), `Solve3D` 2/49/114 (base 114); level 2 equals the base text and order; panels, cluster and `Successful` identical at every level and to base; invalid values 5 and -1 warn and fall back to Summary; old instances read Summary. Severity: status 40 now 2 GH Errors + 1 Warning (base 7 Warnings); success path no Remarks (base 21); `Solve3D` raises the solver's own Warning; `CreateShells` Error + Warning (base Remarks).
- **Status 40 (`SAM_OCCT_NATIVE_FAILED`)**: reproduced on the 38 `PanelsBySolid` house panels and **identical on base and head** (native status 40, `SAM_OCCT_VALIDATE_INPUT` 17 naked edges and 3 self-intersections; the 144-line library output is byte-identical after normalising GUIDs and timings; `Solve3D` -> `CreateAdjacencyCluster` gives 2 spaces and 25 panels on both). Pre-existing and independent of Diagnostics; no geometry or native repair attempted. Correction to the cloud record: `SAM_OCCT_OPEN_SHELL_ANALYSIS` is not produced on this path (only by the vertical-face shell path); corrected in the record.
- **Decisions**: default Summary (owner-chosen, Phase 2 convention) means the default `Diagnostics` list no longer carries Standard/Detailed Info; set `diagnosticDetail_` 2 for the previous full list. Warnings and Errors are never dropped. Severity is the producer's, never inferred from text.
- **Merge**: pinned merge commit after the owner's explicit approval in chat; `sow/2026-Q4` has no branch protection or required reviews, none bypassed. The first merge attempt was blocked by the agent permission check ("merge without review") and was retried only after that approval.
- **Cleanup**: remote `claude/determined-wright-9r0q71` deleted with `--force-with-lease` on `022783aa4861729fee05dbdc55e0218bede6890d` after verifying the remote head equals the approved head, it is contained in `sow/2026-Q4`, no unpushed local commits, no open PR uses it as head or base, not protected, no worktree uses it; the ref is confirmed gone. The local branch was deleted with `git branch -d`. The temporary baseline copy `SAM_OCCT_base_tmp` (a plain folder, not a worktree) was removed. Other worktrees were not touched.
- **Unresolved / limitations**: (1) balloon colours were checked as Grasshopper runtime message levels, not as pixels on an interactive canvas. (2) The 3-warnings-per-code overflow grouping is covered by unit tests only; the house gives at most one Warning per code. (3) `Testing/SAM.OCCT.GrasshopperTests` runs in a plain testhost without Rhino and blocks on a modal "Grasshopper Loading Error" (`SAM.Core.Grasshopper.Query.Clone` -> `ComponentServer`); pre-existing, identical on base, not in hosted CI; they were run with the dialog dismissed by a driver script. (4) The 19 native integration failures remain. (5) Building the Grasshopper projects overwrites `%APPDATA%\SAM` and `Documents\SAM`.
- **Next step**: none required for this PR. Recommended follow-ups, each a separate PR and not started: (a) move `Testing/SAM.OCCT.GrasshopperTests` to the NUnit + `Rhino.Testing` host used by `SAM.Core.Grasshopper.Tests` (Sonnet, medium, new session, Build mode); (b) Phase 4, the OpenStudio / TAS diagnostics adapters (Opus, high, new session, Plan mode).

## Q4 under-split guard and Air/attic closeout - 2026-10-14

- **PRs**: SAM-BIM/SAM_OCCT#76 -> `sow/2026-Q4`, **merged 2026-10-14**, merge commit `79d0332e62be39de24401f448321e63813d41ba6`, head `33d1079838c1ef4af901d7c7de3430f844ed2f0c`. SAM-BIM/SAM_OCCT#77 (stacked on #76, same base), **merged 2026-10-14**, merge commit `3e688afcf8ff6197e0c2ac0c4140d104d15524a5`, head `bb97fe61ce1ead35c218f69214dcb6124156b076`.
- **Status**: complete. Post-merge Build (Windows) succeeded on `79d0332e` and `3e688afc` (GitHub). PR-head CI (build, spdx) was green on both heads before merge. CI builds with `SAM_OCCT_SKIP_NATIVE_BUILD=true`; native behaviour is covered by local integration tests only.
- **Work**: #76: detect and correct sew-before-build under-split in `CreateAdjacencyCluster` (`OcctUnderSplitGuard`, `FaceCoverage`, `FaceCoverageReport`, `OcctBuildOptions`, builder changes, House-TwoStorey-23panels fixture, `HouseUnderSplitIntegrationTests`, `FaceCoverageTests`; record `documentation/House-UnderSplit-Q4.md`). #77: keep Air panels as open boundaries, support an unconditioned attic, keep supplied panels' source parameters through `CreateAdjacencyCluster` (`SourceParameterCarrier`, `AdjacencyCluster.cs`, `SAMOCCTSolve3D`; `HouseAirAndAtticIntegrationTests`, `SourceParameterCarrierTests`; record `documentation/House-AirAttic-Q4.md`). After #76 merged, #77's diff reduced to its own 8 files and merged cleanly (verified with git diff / merge-tree against the new base).
- Manual Rhino/Grasshopper/TAS acceptance PASSED on 2026-10-14 (owner-run, machine-local, not committed): 11 correctly named TAS zones, 57 surfaces, 25/25 apertures matched, 50 aperture parts rebound, UseBEWidths ON volume 481.784 m³, no TAS validation errors, no unnecessary OpeningProperties warnings, PhysicalThickness preserved independently of TBD constructions.
- Merge order (sequential, merge commits, each pinned to its verified head SHA): SAM#194 `755bc514` → SAM_OCCT#76 `79d0332e` → SAM_OCCT#77 `3e688afc` → SAM_Tas#100 `4b253dc7`. `sow/2026-Q4` has no branch protection or required reviews; none bypassed. No review or codex comments existed on any of the four PRs. PRs were drafts and were marked ready immediately before merge.
- Remote task branches deleted with lease guards after verifying head SHA, full merge and no open PRs: SAM `feature/panels-by-solid-q4`, SAM_OCCT `fix/sew-under-split-q4` and `feature/air-panels-attic-q4`, SAM_Tas `feature/panels-by-solid-q4`. Local branches left in place (upstream gone).
- Unresolved (non-blocking): the informational wording "SAM panels are the physical inner surfaces" (SAM_Tas `WorkflowCalculator.cs` UseWidths note and `DIRECT_T3D_ROUTE.md`) is misleading for mid-surface panels; deliberately not changed during the merge. Small follow-up PR. The 19 pre-existing SAM_OCCT native integration failures remain documented and were not reinvestigated.
- **Next step**: none required for this stream. Untracked `Match.cs` and `PaneStampMatch.cs` in the local SAM_OCCT checkout are stray copies of SAM_Tas files, not part of any PR, left untouched.

## Q4 agent instructions rollout closeout - 2026-10-12

- SAM-BIM/SAM_OCCT#75 merged as `17e27cbf796c0ea3431977cd52dbe5add31b549c` (merge commit pinned to approved head `e8b39284ed0afc3731a7a704bd108f569606a3c8`; base `sow/2026-Q4` `c825a406606d2ac0a456431268eeaae538014951`; validated content `d7abc9be9ab2f5864335448f28d53cd81ff3b0ca`). Owner-authorized 2026-10-12 after an independent review (`AGENT_ROLLOUT_REVIEW_2026-10-12.md`, local to the owner's workspace, not committed).
- Docs only: AGENTS.md, plus the rollout record `documentation/Agent-Continuity-Rollout-Q4.md`. OCCT `CLAUDE.md` content untouched (already imports `AGENTS.md`). No product code, build, workflow, dependency pin or tool changed; this closeout is the only `PROJECT_PROGRESS.md` change.
- Validation: local documentation checks and commands are in `documentation/Agent-Continuity-Rollout-Q4.md` (`git diff --check`, file scope, UTF-8/LF/no BOM, import). Hosted checks at the approved head: build success (run 38257684835); spdx success (run 38257684679). Dependency selection: the build log shows no sibling dependency clones.
- Cleanup: remote docs/agent-instructions-rollout-q4 deleted with an expected-SHA lease on e8b39284ed0afc3731a7a704bd108f569606a3c8 after confirming it is contained in sow/2026-Q4 and no open PR uses it as head or base; the local branch and its worktree are preserved (worktree in use). Other branches, worktrees and the frozen quarters were not touched.
- Remaining gaps: no agent-client behaviour or token benchmark has been run.
- Exact next step: Continue from the shared `AGENTS.md`. Open item carried from the pilots: verify on each installed agent client, in a fresh Q4 session, that it follows the instructions without loading the full progress history, and record the result.

## Q4 agent continuity pilot closeout — 2026-10-12

- [SAM_OCCT#74](https://github.com/SAM-BIM/SAM_OCCT/pull/74) merged as `3d0a4725ba92ba65f2253501bf3866e12c783b76` (base `sow/2026-Q4` @ `e2724293`), reviewed head `9957f9acc42f17ca7474a59ca5482a047c0181ba` (validated content head `53a19b4bbb92dd98d3b57490cd601fad298fc329`). Merge commit; branch preserved. Owner-authorized; ZiolkowskiJakub's review is required only for merges to `master` (owner decision), and that review request remains open.
- Docs only, three files:
  - `AGENTS.md`: heading-first, task-specific progress reads; section position is not a period marker; SAM-BIM-only operations; quarter transition with the release-promotion closeout on the outgoing `sow` branch, never `master`; handoff evidence rules; `[skip ci]` closeouts.
  - `CLAUDE.md`: adds the `@AGENTS.md` import. The legacy text is unchanged, and master's `CLAUDE.md` (blob `14a41e6`) must be preserved without the import at promotion.
  - Record: `documentation/Agent-Continuity-Pilot-Q4.md`.
- Validation:
  - Local Linux cloud run of the record's Bash block passes at the content and final heads: only the three files changed; `PROJECT_PROGRESS.md` untouched on the PR; footprint measurement `16547 2317`. The PowerShell block was not run on Windows.
  - GitHub on the exact head: `build` (windows-2022) run `38246819673` and `spdx` run `38246819521` green.
  - No product build or native tests were run (docs-only change), and there is no agent-client token benchmark.
  - The machine-local organisation audit stays on the owner's workstation and is not committed.
- Review:
  - The Copilot re-review failed before reviewing (HTTP 402 quota); Claude acted as reviewer at the owner's direction and found no substantive findings.
  - Kimi's review was supplied externally by the owner and is not on GitHub.
  - Copilot thread `discussion_r4246653284` is answered and left unresolved for its reviewer.
- Owner-authorized layout label in this commit: `## Current status` is marked as superseded bootstrap text, and `## Last updated` adds this entry. Verified that no Q4 entry sits beneath the frozen Q3 heading, so nothing was moved. No entry text was rewritten.
- Remaining: companion SAM#191 is independent (merged `02bbafb8`, SAM closeout `46e96b72`).
- Exact next step: on each installed agent client (Claude/Codex/Cursor/Hermes), start a fresh Q4 session and verify that it follows `AGENTS.md` without reading the full history, recording input/cache tokens and handoff correctness before any wider rollout. Quarter-transition steps happen only on owner instruction.

## Icon migration closeout — 2026-10-11

- [SAM_OCCT#73](https://github.com/SAM-BIM/SAM_OCCT/pull/73) merged as `422f65b69732c06e5b9dc4422d5a2681fa42dd94`; owner authorized merging after green/safe validation. Feature branch preserved.
- Completed frozen SAM#179 glyph/palette/badge migration; component GUIDs, APIs, namespaces, metadata and behavior preserved. Icon resources, manifests/generation kit, token assignments and PR validation record changed; no unrelated production refactor.
- Fresh local `Release` build PASS; source guard 37 token swaps / 0 non-icon C# changes (standard SPDX headers and additive resource properties excepted); 37 resource references / 0 errors. Final-head GitHub checks passed before merge. Available regression test results are recorded in `documentation/Icon-Migration-Validation-2026-10-11.md`; hosted Rhino smoke is not claimed as a fresh pass.
- Revit-family additional builds: 2025/2027 passed where applicable. OCCT native build and native integration cases were not required for resource-only changes; skips remain documented.
- Remaining: no known blocker for this merged icon PR. SAM_Building and separate local test/environment failures elsewhere remain tracked in the organisation audit; unrelated PR9 is not merged by this task. All network operations target SAM-BIM; historical external integration/attribution text is unchanged.
- Exact next step: owner visual review of merged icons in the installed host, then continue other work from current Q4. No installer/submodule repin is included in this closeout.


## Branch

`sow/2026-Q4` - bootstrapped 2026-10-06 from `master` `25801568`. Frozen Q3 record: `sow/2026-Q3` @ `64980377` (not modified).

## Last updated

2026-10-12 (agent continuity pilot closeout, SAM_OCCT#74). Earlier: 2026-10-06 (Q4 icon-redesign migration).

## Current status

Superseded bootstrap status (2026-10-06), kept verbatim: this section through `## Next step` describes the bootstrap state. Current state is in the dated closeout sections.

Q4 branch cut from `master` `25801568`, which is the exact commit pinned in SAM_Deploy's frozen Q3 baseline (`v20261006.1`). Bootstrap added only internal docs (this file, `AGENTS.md`) and a narrow CI branch-reference update (see Decisions). No product source changed. No Q4 product work has started.

## Q4 priorities

Not yet set by the owner. Record them here at the first Q4 planning pass. Known carry-over work is listed below.

## Known carry-over work

- **SAM Grasshopper icon redesign - PR #71** (`feature/sam-gh-icon-redesign` @ `5f2f9ab6`, open, base `sow/2026-Q3`, not merged). Analysed 2026-10-06: the branch carries only its own 4 icon-only commits (`d319a93`, `2e980be`, `0ca4851`, `5f2f9ab`) on top of Q3 commit `e9b453bd`. Those commits are not reachable from `sow/2026-Q4` (Q4 is built on the promoted `master` line), so a plain retarget would list 30 commits. Replaying exactly those commits onto `sow/2026-Q4` @ `a7f04242` is conflict-free (verified commit-by-commit with `git merge-tree`; identical to the net-diff merge). Planned action: rebase-onto Q4 as a new branch + PR, then close this one; owner-approved controlled task, not yet executed. **Update:** migrated; replacement Q4 PR SAM_OCCT#73 (see the icon-redesign migration section); this old PR stays open for now.
- Branch `archive/pr61-phase2` - obsolete / owner decision: archive branch, 31 commits not in Q3 (last 2026-07-17).
- Branch `fix/input-changes` - owner decision: 1 commit not in Q3 (last 2026-08-04).

## Repository-specific next steps

- Await Q4 planning. Open PRs for Q4 work against `sow/2026-Q4`.
- Follow the continuity convention in `AGENTS.md` for every PR and closeout.

## Decisions / assumptions

- Q4 base is `master` `25801568`; the internal files were recovered from `sow/2026-Q3` into this branch only, never onto `master`.
- Q4 history intentionally does not contain the Q3 branch history (the maintained `master` is the promoted Q3 line, which is not a descendant of `sow/2026-Q3`); the frozen `sow/2026-Q3` branch is the permanent record.
- Historical Q2/Q3 content below is kept as evidence; its branch names, SHAs and next steps describe Q3 and are not current instructions.
- CI: `build.yml` dependency checkout of SAM/SAM_Solver moved from `sow/2026-Q3` to `sow/2026-Q4` (it was hard-coded; without this Q4 builds would compile against the frozen Q3 SAM).

## Validation

- Bootstrap verified 2026-10-06: `sow/2026-Q4` was created at exactly `25801568` and the push was a normal (non-forced) branch creation.

## Issues / blockers

- None at bootstrap.

## Next step

- Owner to set Q4 priorities; then start the first Q4 task from this branch.

## Q4 operational cleanup (2026-10-06)

- Reviewed every active Q2/Q3 reference in this repository on `sow/2026-Q4` (workflow branch filters, dependency-branch resolution, `.gitmodules`/validation, docs). Historical Q2/Q3 mentions (feature documentation records, the frozen Q3 section below) are intentionally unchanged.
- Changed (`a7f0424`): the dependency branch was hard-coded to `sow/2026-Q4` (a bootstrap bump from Q3); each dependency now resolves to its newest `sow/YYYY-Qn` branch, falling back to the default branch if there is none. Resolves to `sow/2026-Q4` today.
- Checked, no action: the `github.repository_owner == 'SAM-BIM'` build guard (intentional; its comment names HoareLea only to explain why the guard exists), CODEOWNERS (SAM-BIM owners), and workflow secrets (no HoareLea-named secret). The local `upstream` (HoareLea) remote is preserved.
- Carry-over: **SAM Grasshopper icon redesign - PR #71** (`feature/sam-gh-icon-redesign` @ `5f2f9ab6`, open, base `sow/2026-Q3`, not merged). Analysed 2026-10-06: the branch carries only its own 4 icon-only commits (`d319a93`, `2e980be`, `0ca4851`, `5f2f9ab`) on top of Q3 commit `e9b453bd`. Those commits are not reachable from `sow/2026-Q4` (Q4 is built on the promoted `master` line), so a plain retarget would list 30 commits. Replaying exactly those commits onto `sow/2026-Q4` @ `a7f04242` is conflict-free (verified commit-by-commit with `git merge-tree`; identical to the net-diff merge). Planned action: rebase-onto Q4 as a new branch + PR, then close this one; owner-approved controlled task, not yet executed.
- Full cross-repository record, migration table and owner decisions: `SAM_Deploy:sow/2026-Q4` `PROJECT_PROGRESS.md`.

## Q4 icon-redesign migration (2026-10-06)

- Old PR: SAM-BIM/SAM_OCCT#71 (`feature/sam-gh-icon-redesign` @ `5f2f9ab6`, base `sow/2026-Q3`) - **preserved, open, untouched**.
- New branch `feature/sam-gh-icon-redesign-q4` cut from `sow/2026-Q4` @ `01a528fa`; new PR **SAM-BIM/SAM_OCCT#73** (base `sow/2026-Q4`), feature head `f71976c3`. **Not merged.**
- Replayed (old -> new, `cherry-pick -x`; commit set taken from the GitHub PR metadata): `d319a93`->`7327f15`, `2e980be`->`e0366d5`, `0ca4851`->`439e2e2`, `5f2f9ab`->`06c3d11`; replay-only tip `06c3d11c`; plus one new docs commit `f71976c` pointing the PR record at the new PR. No Q3 history imported.
- Verified at the replay-only tip, before the record commit: result tree identical to the net-diff merge of the old feature onto Q4 (`de3bc0fa3e`); same aggregate and per-commit `git patch-id`, file set (156 files), numstat and blobs as the old PR; no workflow/`.gitmodules`/`AGENTS.md`/`PROJECT_PROGRESS.md`/solution changes. The final PR head is not tree-identical to the old feature by design (extra documentation-only commit).
- Validation: `check_source.py origin/sow/2026-Q4` OK, `check_assemblies.py` OK, local build 0 errors, relevant tests green (see the PR body); PR CI `build` success, `spdx` success; mergeable: mergeable.
- Next: owner decides whether/when to close the old PR; merge remains the maintainer's call.

---

# Historical record - 2026-Q3 (frozen)

Source: last revision of the file on `sow/2026-Q3`, commit `65235dc` (the file was removed from the Q3 tip by `bb8fe80`; `sow/2026-Q3` tip is `64980377`). Preserved verbatim except that heading levels are shifted down one. Everything below describes Q3 and is not a current instruction.

## Project Progress

### Branch
`feat/h12-occt-provenance-stamping` (base `sow/2026-Q3` @ `2afaf029`)

### Last updated
2026-09-17

### Current status
H12 release-provenance fix implemented and locally verified (managed + native). Not yet
opened as a PR pending final report review.

### Completed
- Root `Directory.Build.targets`: stamps `AssemblyFileVersion`/`AssemblyInformationalVersion`
  only, only when CI/release supplies `SAMVersion` (validated `^\d+\.\d+\.\d+\.\d+$`, fails
  clearly if malformed), only for non-test / `GenerateAssemblyInfo=false` projects. Never
  emits `AssemblyVersionAttribute`; never touches `AssemblyVersion`/`Deterministic`/
  `GenerateAssemblyInfo`. Defines `SAM_FILEVERSION_STAMPED` in the same conditioned target
  that writes the generated file (coupled by construction).
- Guarded the 5 legacy `AssemblyFileVersion("1.0.*")` lines with
  `#if !SAM_FILEVERSION_STAMPED` in: `SAM_OCCT/SAM.Analytical.OCCT`,
  `SAM_OCCT/SAM.Geometry.OCCT`, `Grasshopper/SAM.Analytical.Grasshopper.OCCT`,
  `Grasshopper/SAM.Core.Grasshopper.OCCT`, `Grasshopper/SAM.Geometry.Grasshopper.OCCT`.
  Their `AssemblyVersion("1.0.*")` lines are untouched. The other 3 in-scope assemblies
  (`SAM.Core.OCCT`, `SAM.Analytical.OCCT.Solver`, `SAM.Geometry.OCCT.Solver`) had no
  `AssemblyFileVersion` attribute at all and needed no source edit.
- `native/SAM.Occt.Native/src/version.rc.in` (new): Windows VERSIONINFO template
  (`FileVersion`, `ProductVersion`, `ProductName=SAM_OCCT`,
  `OriginalFilename=SAM.Occt.Native.dll`, `FileDescription`). `CMakeLists.txt`: reads
  `SAMVersion`/`InformationalVersion` from the environment; when `SAMVersion` is set (and
  MSVC), validates the format, `configure_file`s the template and adds it to
  `target_sources`. Absent `SAMVersion` -> resource not built at all, zero change to local
  dev builds. No native `.cpp`/`.h`/exports/ABI/linking touched.
- `.github/workflows/build.yml`: added a `Compute SAMVersion` step (same convention as
  `SAM_Deploy/installer.yml` and sibling repos), threaded `SAMVersion`/
  `InformationalVersion` into the Restore+Rebuild step and both `dotnet test` invocations
  (tests rebuild the referenced SAM.*.OCCT projects and would otherwise silently overwrite
  the CI-stamped Release DLLs with local-dev-fallback ones), and added a final
  **Assert H12 provenance** step that checks, for all 8 SAM-owned managed assemblies:
  `FileVersion == SAMVersion`, and that `AssemblyVersion` was *not* changed (3 stay
  `0.0.0.0`, 5 stay shaped `1.0.x.y` and are never equal to `SAMVersion`). Native DLL is
  not built in this CI (`SAM_OCCT_SKIP_NATIVE_BUILD=true`, unchanged) - native provenance
  is checked later in SAM_Deploy per the approved plan.

### Decisions / assumptions
- Did not import the standard SAM `Directory.Build.props` (it also drives
  `AssemblyVersion`/`Deterministic`, forbidden here) - wrote a narrower
  `Directory.Build.targets` instead, matching the plan exactly.
- `AssemblyInformationalVersion` falls back to `$(SAMVersion)+$(SAMSourceRevision)` only
  when CI didn't already supply `InformationalVersion` directly (mirrors the standard SAM
  `_GenerateSAMVersionFile` pattern).

### Files changed
- `Directory.Build.targets` (new)
- `SAM_OCCT/SAM.Analytical.OCCT/Properties/AssemblyInfo.cs`
- `SAM_OCCT/SAM.Geometry.OCCT/Properties/AssemblyInfo.cs`
- `Grasshopper/SAM.Analytical.Grasshopper.OCCT/Properties/AssemblyInfo.cs`
- `Grasshopper/SAM.Core.Grasshopper.OCCT/Properties/AssemblyInfo.cs`
- `Grasshopper/SAM.Geometry.Grasshopper.OCCT/Properties/AssemblyInfo.cs`
- `native/SAM.Occt.Native/CMakeLists.txt`
- `native/SAM.Occt.Native/src/version.rc.in` (new)
- `.github/workflows/build.yml`

### Validation (all run locally on this machine, real builds - not simulated)
- **Baseline capture**: snapshotted the pre-existing `build/` output (matches
  `sow/2026-Q3` @ `2afaf029`, the frozen SAM_OCCT pin) before any rebuild. Confirmed the
  defect exactly as scoped: 5 assemblies report `FileVersion`/`ProductVersion` as the
  literal string `"1.0.*"` (CLR does not expand the wildcard for `AssemblyFileVersion`),
  `AssemblyVersion` `1.0.9755.33908`/`...33909` (time-derived); 3 assemblies are
  `0.0.0.0`/`0.0.0.0`/`0.0.0.0` for all three fields.
- **Local dev regression check** (`msbuild SAM_OCCT.sln /t:Rebuild`, no `SAMVersion`):
  build succeeded (exit 0, no errors). All 8 assemblies unchanged in *kind* of value: 5
  still literal `"1.0.*"` FileVersion/ProductVersion with a new time-derived
  `AssemblyVersion`; 3 still `0.0.0.0` across the board. Public-API reflection dump
  (types + public/protected members via `System.Reflection`, all 8 assemblies) is
  **byte-identical** to the baseline dump except for the expected time-derived
  `AssemblyRef` version numbers on `SAM.Analytical.OCCT`/`SAM.Geometry.OCCT` - zero type,
  member, or signature differences.
- **Release stamping check** (`msbuild SAM_OCCT.sln /t:Rebuild
  /p:SAMVersion=2026.3.214.0 /p:SAMSourceRevision=testh12abc`): build succeeded. All 8
  assemblies: `FileVersion=2026.3.214.0`, `ProductVersion=2026.3.214.0+testh12abc`.
  `AssemblyVersion` unchanged in kind (3x `0.0.0.0`, 5x `1.0.x.y`, none equal to
  `SAMVersion`). Same public-API reflection diff against baseline: zero differences beyond
  the expected time-derived `AssemblyRef` numbers.
- **Native regression check** (`build-native.ps1`, no `SAMVersion`): build succeeded.
  `dumpbin /exports` and `/dependents` identical to the pre-existing baseline
  `SAM.Occt.Native.dll` (byte-for-byte tool output, ignoring the dumped file path itself).
- **Native release stamping check** (`build-native.ps1`, `SAMVersion=2026.3.214.0`,
  `InformationalVersion=2026.3.214.0+testh12abc`): build succeeded (re-linked to add the
  resource). `FileVersionInfo` on the output: `FileVersion=2026.3.214.0`,
  `ProductVersion=2026.3.214.0+testh12abc`, `ProductName=SAM_OCCT`,
  `OriginalFilename=SAM.Occt.Native.dll`. `dumpbin /exports` identical to baseline (same
  ordinal/name list). `dumpbin /dependents` identical to baseline (same DLL import list).
  Only the added `.rsrc`/VERSIONINFO differs, as expected. No `.cpp`/`.h` source touched
  (confirmed via `git diff --stat sow/2026-Q3` - only `CMakeLists.txt` and the new
  `version.rc.in`).
- **CI assertion dry-run**: extracted the new "Assert H12 provenance" PowerShell block and
  ran it standalone against the real local build tree - PASSES with
  `SAMVersion=2026.3.214.0` (as above), and correctly FAILS (throws, lists every mismatch)
  when given a deliberately wrong `SAMVersion=9999.9.999.0`.
- Full `git diff --stat sow/2026-Q3`: 6 files modified (+46/-0 total in the 5
  `AssemblyInfo.cs` + `CMakeLists.txt`), 2 new files. No application `.cs`/`.cpp`/`.h`
  source touched anywhere.

### Known non-blocking issue found during validation (OUT OF SCOPE - not fixed)
`Grasshopper/SAM.Core.Grasshopper.OCCT/SAM.Core.Grasshopper.OCCT.csproj` has a
pre-existing (not introduced by this branch - confirmed via
`git diff sow/2026-Q3 -- <path>` = empty) `OutputPath` typo for `Release|AnyCPU`:
`..\build\` (i.e. `Grasshopper\build\`) instead of `..\..\build\` (i.e. repo-root
`build\`, which is what its own `Debug|AnyCPU` config and every sibling project uses).
Effect: a Release rebuild of this one project lands in `Grasshopper\build\`, not
`SAM_OCCT\build\`, so a stale/older copy can be left sitting in `SAM_OCCT\build\`.
This fix's stamping mechanism works correctly on the project regardless (verified above by
reading its actual Release output location) - this is a separate, unrelated packaging-path
defect, not a provenance defect, and per the H12 scope lock it was **not** fixed here.
Flagged for the owner / a separate follow-up; the SAM_OCCT CI's new H12 assertion step
searches recursively so it is not fooled by this. **This may also affect what SAM_Deploy's
installer actually packages for this one DLL - worth checking when SAM_Deploy's
whole-payload audit script runs.**

### Issues / blockers
- None blocking. Native SAM_OCCT_SKIP_NATIVE_BUILD stays `true` in CI (native not built
  there); native provenance is proven locally here and will be checked again by the
  SAM_Deploy audit script against the real installer payload.
- See "Known non-blocking issue" above - not a blocker for this PR, flagged for follow-up.

### Next step
- Open PR `feat/h12-occt-provenance-stamping` -> `sow/2026-Q3` in `SAM-BIM/SAM_OCCT`.
- After merge: SAM_Deploy follow-up (bump SAM_OCCT pin, add
  `.github/scripts/audit-payload-versions.ps1`, wire it into `installer.yml`, correct
  `RELEASE_VALIDATION.md` H12 wording + run-210 erratum) per the approved plan.
