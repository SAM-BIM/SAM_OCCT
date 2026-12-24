# Motion-stable Clean3D and Extend3D (issue #93)

Status: draft PR SAM-BIM/SAM_OCCT#112, `claude/93-motion-stable-panels-q4` into `sow/2026-Q4`. It now contains the stepped walls (SAM-BIM/SAM_OCCT#117) and the native fix (SAM-BIM/SAM_OCCT#118). The owner approved all three and the changed expectations on 2026-12-24. **Next step: merge into `sow/2026-Q4` when the hosted `build` and `native` checks pass on the final head.** The sections after the next one are history; where they differ, the next section holds.

Tested content: `eaf2c6c` (next section); before it `004add0`; before the second merge it was `b38ac0c`, the first merge plus the two fixes. The room tables below are for `660990e`, before it. Dependencies: SAM `74c67019` and SAM_Solver `a208875b`, the heads of `sow/2026-Q4`, which contain SAM-BIM/SAM#247 and SAM-BIM/SAM_Solver#18. Product code was built at `20f6b4b`; `660990e` adds inventory lines only.

## Approved expectations on the combined code, 2026-12-24

Tested content: this PR at `cc6366b`, #117 at `d4fad7b` plus its test for the rebuild rule, #118 at `653b96a` with its rebuilt native library (SHA-256 starts `9d6605856c30b307`), SAM `74c67019`, SAM_Solver `a208875b`.

**Reviews.** Independent reviews of #112, #117 and #118 recommend approval. Their conditions are met: #112 reaches Q4 only together with #117 (alone, Towers forced managed at band 0.21 loses every room in some tilted poses), the outside-cell test is repaired, the rebuild rule has a test, and the endless run of `Create.Spaces` is fixed first.

**Owner decisions.** 44 changed values accepted; the 2 sewn-closure tests expect `SAM_OCCT_SEW_SUCCESS`; 6 tests check the conforming free-edge count (0) instead of the native count, which changes when the same model is turned. The 45th value was refused on #112 alone because a room was lost; with #117 that room is back and the values below are accepted.

| Towers, forced managed | Old | New |
|---|---|---|
| `ForceManagedTowers`, band 0: rooms | 24 | 30 |
| west, far-west, south (m3) | 159.479, 76.994, 238.960 | 155.193, 78.869, 244.248 |
| south-east, north-east, middle (m3) | 155.536, 159.373, 113.717 | 158.978, 155.193, 116.233 |
| Grasshopper `CreateShells`, sewn, band 0: rooms, west, middle | 24, 159.479, 113.717 | 30, 155.193, 116.233 |
| Grasshopper `CreateShells`, sewn, band 0.21: rooms, west, middle | 27, 174.145, 119.364 | 30, 159.373, 119.364 |
| Grasshopper `CreateShells`, not sewn (2 cases): rooms | 24 | 30 |

**Known fault, not correct behaviour:** Towers still misses two drawn rooms, 111.8 and 88.4 m3 at band 0, 88.4 and 61.0 m3 at band 0.21. Q4 misses them too, among seven and four. A Warning names them.

**Baseline.** 31 known failures now pass and are removed (52 to 21 entries, none added). The inventory has 915 tests.

**Outside-cell test.** The first version passed without the fix. It now replays the exact 187 faces for which the native build returned the outside as a cell; without the fix it fails.

| Check | Result |
|---|---|
| Unit tests | 2355 passed |
| Native, rebuilt library | 915 tests: 894 passed, the 14 known failures, 7 not run. Run in two parts: 912 before the Towers values were changed, then the two Towers cases and the 3 tests of #118 |
| Grasshopper | 71 passed with native; 59 passed and 12 skipped without |

One Grasshopper run stopped in the test start-up: two threads waited for each other while loading assemblies (`GrasshopperTestAssembly.OnAssemblyResolve`). No product or native code was involved, that file is not changed here, and four repeats passed. Hosted CI does not run these tests.

**Deployment.** `SAM.Occt.Native.dll` must be rebuilt and shipped. The ABI version is unchanged, so an old library still loads and can still hang.

**Open, separate work.** Steep stairs typed `Floor` can lay an upright hall on its side (no room lost in the cases seen). Spaces are refused or incomplete for some tilted Towers although all rooms are there. The kernel can still return other false holes; none hung. Rhino was not run and solve times were not measured on the combined code.

## Second review, 2026-12-24: steep tilt fixed

Tested code: `eaf2c6c`. Later commits change only this record. The review of `beec929` ended in REVISE with one blocker. In its 245 paired cases 54 were better than Q4 and 3 worse: this blocker and two poses of Towers (#117).

**Fault.** Two-level tilted, turned a further 20 degrees about X, gave 2 rooms and refused spaces (Q4: 31 and 30). Its floors then lie 23.6 degrees off horizontal.

**Cause.** `LevelFrame.ModelUp` finds floors within 20 degrees of horizontal. Beyond that there was no upright frame and the model was conditioned in world axes. There the result is unstable, on Q4 too: two poses equal to 1e-14 m gave 41 rooms or 2.

**Fix.** Beyond 20 degrees the floor direction the caller already passes (`Up`) is the reference, but only when the walls fit it better than world Z. A steep ramp does not tilt the model. The weights are measured in the same frame.

**Second fault, found while testing.** In one pose the native build returned the outside of the model as a cell of -6738 m3, and the spaces were refused. Such a cell is now removed when its volume is minus the sum of the others (0.1 %) and it encloses them; the face history follows. Any other negative cell is kept for the existing checks. The message is `SAM_OCCT_OUTSIDE_CELL_REMOVED`.

| Rooms, forced managed, band 0 | `beec929` | Now |
|---|---|---|
| Two-level tilted, 17 poses, 12 of them tilted by 16.3 to 40 degrees | 0 to 42 | the same 42 in every pose, 42 spaces |
| Whole level tilted, X +10 / -10 | 20 / 21 | 22 / 22 |
| Revit-home, X 21, 25, 35 and Y 25 | 6 | 7 |
| AdjacencyCluster-home, X 21, 25, 35 | 20 | 18, as stored |
| Towers, X 21, 25, 35 and Y 25 | 29 to 31 | 28, as stored |

At band 0.21, two-level tilted at X 20 gives 42 (before 37). Turned 17 or 30 degrees or shuffled, eight models are unchanged.

| Check on `eaf2c6c` | Result |
|---|---|
| Unit tests | 2310 passed (13 new) |
| Native, full | 899: 825 passed, 67 failed, 7 not run. The 10 new tests pass; no other test changes outcome |
| Grasshopper | 59 passed and 12 skipped without native; with native 67 passed, the same 4 failed |
| Merged locally with #117 (`0aa2b61`), no conflict | Unit 2331 passed. Two-level tilted 44 rooms and 44 spaces in four steep poses; Towers 30 and 30 in five of six poses |

**For the re-pin.** The same 53 expectations change, but the proposed volume moves for whole level tilted (3421.671 to 3434.259 m3; 3421.694 to 3434.259 in PostMergeGuard) and tilted two spaces (733.399 to 732.678 m3).

**Limits.**

- Towers is refused or not at a steep tilt as it is upright: four steep poses gave 29 to 31 rooms before, three of them with spaces; now 28, and X 35 alone has spaces. #117 repairs this, except that Y 25 then gives 29 rooms, not 30.
- Solve time was not measured again. The full native suite was not run on the merge with #117.
- The floor direction comes from the panel types. A model without floor or roof panels has no reference beyond 20 degrees.

## Update 2026-12-24: Q4 `0e7252a` merged in (#115, #116), sloping roofs fixed

Tested code: `004add0`, with SAM `74c67019` and SAM_Solver `a208875b`. The merge had no conflict. Later commits change only this record.

**Fault, found by the tests of #116.** Forced managed, a 10 x 4 m room under a roof that falls 10 mm gave three cells, two of them invented. A fall of 50 mm or more lost most or all of the room. Q4 is right at every fall from 0 to 0.9 m. The first commit of this branch was right too; `356227c` introduced it.

**Cause.** `356227c` conditions a tilted model in its own upright frame and read "up" from the largest cap area. The roof of a room under one slope is larger than its floor, so the room was conditioned on the roof.

**Fix.** `LevelFrame.ModelUp` now takes the cap direction to which the walls stand upright, and keeps world Z when it fits the walls as well. Without walls the cap area decides, as before. #115 uses the same rule for room skins.

**Tests.** 11 new unit cases and 10 new native cases (one and two rooms, falls of 10 mm to 0.9 m, turned and tilted). Two tests of #116 now describe this branch:

- A cavity joined in parts keeps all six rooms. Q4 merges two of them.
- Towers, forced managed, band 0: two drawn rooms are missing (111.8 and 88.4 m3) and two are joined. Both are named in a Warning.

| Check on `004add0` | Result |
|---|---|
| Unit tests | 2297 passed |
| Native, full | 889: 815 passed, 67 failed, 7 not run. No outcome or message changes against the last run (782); all 107 added tests pass |
| Grasshopper | 59 passed and 12 skipped without native; with native 67 passed, the same 4 failed |
| Rooms, 11 models, 2 bands, 5 poses (110 cases) | Same rooms, volumes and spaces as before the fix |
| Baseline, unchanged | The same 53 changed expectations, 31 known failures now pass |

**Correction: this branch is not better than Q4 in every pose.** Drawn rooms missing / joined, forced managed, in the three of the 110 cases where the sum is higher than on Q4:

| Case | Q4 | This branch |
|---|---|---|
| Corrected tilted Tower, tilted by a further 20 degrees, band 0 | 4 / 0 | 5 / 0 |
| Corrected tilted Tower, as stored, band 0.21 | 4 / 0 | 0 / 5 |
| Towers, turned by 30 degrees, band 0 | 3 / 0 | 2 / 2 |

At band 0 the spaces are also refused, where Q4 makes them, for Towers as stored, reversed and moved, and for the corrected tilted Tower as stored. The tables below cover only the poses named there.

**Stepped walls: separate PR (owner decision of 2026-12-24).** On this branch Towers at band 0 is still refused, because two drawn rooms run together at a wall with a stepped base. The fix is a contact repair and is not included here. It is in draft PR SAM-BIM/SAM_OCCT#117 (`claude/stepped-wall-caps-q4`, based on this branch), with its own record `Stepped-Wall-Contact-Q4.md`: Towers gives 30 rooms and 30 spaces, two-level tilted 44 of 44 as stored, and 52 expectations change instead of 53. After this PR merges, change the base of #117 to `sow/2026-Q4` before this branch is deleted. Review this PR first.

**Hosted checks on `f7db0ec`.** `build`: 2297 unit tests passed; the same 4 pinned values fail as before. `native`: 889, 815 passed, 67 failed, 7 not run, with the same failures and messages as the hosted run of `e8ac8bd`. Both stay red until the re-pin is approved. `spdx` passes.

## Merge of Q4 `9dac14c` (#113, #114)

One conflict, in `Panel3DSnapSolver.cs`; both sides are kept. A model tilted by up to 20 degrees is cleaned in its upright frame here, so the Air panels of #113 are turned into that frame and the reported places are turned back. #113 tested tilt at 30 degrees only, so `CleanAndExtend_ModelCleanedInItsUprightFrame...` is new (10 degrees, 4 cases). Its two clean-stage cases fail when the frame is not followed.

| Check on `b14838d` | Result |
|---|---|
| Unit tests | 2170 passed |
| Native, full | 774: 699 passed, 68 failed, 7 not run |
| Against the run of `660990e` | Same outcome and message for all 750 tests, except one that now passes (below). Of the 24 tests from Q4, 23 pass |
| Grasshopper | 59 passed and 12 skipped without native; with native 67 passed, the same 4 failed |
| `Compare-NativeBaseline.ps1`, baseline unchanged | 54 changed expectations, 31 known failures now pass, no missing or unlisted test |

`Spaces_TwoLevelTiltedManagedPath...` passes, because #114 no longer refuses a closed building on the native count. Softhouse, the 20 buildings of #113, the motion probes outside the suite and Rhino were not repeated on the merge.

**Two findings, as they stood on the merge. Both are fixed, see the next section:**

1. **An authored wall can be left out without a warning.** `Spaces_InternalWallRemoved_IsStillRefused` (#114) fails. `AdjacencyCluster-home` without one internal wall leaves the next wall hanging (source 43, 3.147 m2). Q4 publishes that wall as a loose face with a Warning, finds 3 conforming free edges and refuses the spaces. Here the rule of `2828d5c` adopts the closed rebuild, the wall is not published, the conforming count is 0 and 17 spaces are made. The 17 rooms and 601.301 m3 are the same in both. The only message about the wall is an Info that says it was re-added. Revit-home shows the same effect: 16 sources without an output face, Q4 2. On the other six cases compared, fewer sources or none are left out than on Q4. The test is not changed.
2. **`Create.Spaces` loses one space of the intact `AdjacencyCluster-home`.** 18 cells, but cell 8 is classified Exterior and only 17 spaces are made, as stored and reversed. Q4 makes 18. `3fc5ac3`, before the merge, has the same defect. The room comparisons below count cells, so they did not show it. Moved by 1 m, `3fc5ac3` refuses the spaces and the merge makes 18.

## The two merge findings

**1. An authored wall was left out without a warning. Fixed.** The consolidation rebuild holds the faces of its rooms only, so a retained input face that bounds no room is not in it. Now a retained face with a part standing inside a room is published after the room faces, with its source, and named in a Warning. Its free edges count. Any other retained face whose source has no output is left out, as before, but named in a Warning. The rooms are not touched. `Spaces_InternalWallRemoved_IsStillRefused` passes unchanged.

Not every retained face can be published: the six of two-level tilted (band 0) lie outside every room, and with them the sewn rebuild returns 0 of its 42 rooms.

**2. `Create.Spaces` lost spaces. Fixed.** The rooms were right; the test for "outside the building" was not. `CellClassifier` sews the published faces once more and calls a room Exterior when its centre is outside that build. Since #95 that build keeps faces the sewing leaves out, and for some face orders it then fuses rooms into a solid of negative volume (Home: 15 cells, one of -27.679 m3, 545.942 of 601.301 m3). The other way of sewing fails on other models, which is why #95 changed it. A room is now Exterior only when both builds leave it outside; the second is built only when the first does. On 12 fixtures as stored, reversed and moved 1 m, no room is outside both.

Spaces, managed route, stored / reversed. The default route gives the same on Home and Face3D-home; no other fixture changes there.

| Fixture | Rooms | Q4 | Merge `b14838d` | Now |
|---|---|---|---|---|
| AdjacencyCluster-home | 18 | 18 / 18 | 17 / 17 | 18 / 18 |
| Face3D-home | 20 | 20 / 20 | 20 / 6 | 20 / 20 |
| Revit-home, solved July | 10 | 10 / 10 | 8 / 9 | 10 / 10 |
| Two-level tilted | 42 | 29 / 26 | 42 / 38 | 42 / 42 |
| Towers, forced managed, band 0 | 28 | 24 / 26 | 28 / 28 | **refused / refused** |

The other seven fixtures give one space per room in both orders, and none has fewer than on Q4.

**Towers, forced managed, band 0: still refused here, repaired in #117.** A wall skin (sources 93, 97 and 99, 18.322 m2) stands inside a 149.172 m3 room, so the wall is published, 11 conforming free edges are counted and the spaces are refused. That room is two authored rooms run together, about 75 and 61 m3: the first native build already misses the wall between them. A sewn count of the published panels gives 26 rooms instead of 28 (Q4 24). Q4 makes 24 spaces, but leaves out four ground-floor rooms and logs their walls as re-added. The default route (32 rooms, 32 spaces) and band 0.21 (30 rooms) are not affected. The refusal follows the same rule as finding 1.

| Check on `b38ac0c` | Result |
|---|---|
| Unit tests | 2174 passed (4 new) |
| Native, full | 782: 708 passed, 67 failed, 7 not run. 8 new tests, all pass; 7 of them fail without the fixes |
| Against the merge | One test changes outcome: the internal-wall test now passes. One message changes: the outdated Towers pin of 21 cells sees 26, not 28 |
| Grasshopper | 59 passed and 12 skipped without native; with native 67 passed, the same 4 failed |
| `Compare-NativeBaseline.ps1`, baseline unchanged | 53 changed expectations, 31 known failures now pass, no missing or unlisted test |

## Review findings

| # | Finding | State | Evidence |
|---|---|---|---|
| 1 | Published room geometry | Fixed | Two-level tilted, bands 0 and 0.21: 42 rooms (Q4 29). Direct and sewn rebuilds of the published faces return all 42 one to one: same volume, closed, disjoint, same 66 shared boundaries, 0 conforming free edges. The 626 m3 block is kept |
| 2 | Strict partition coverage | Fixed | No width allowance. Missing dividers of 80, 101, 120 and 500 mm are reported. Only an overshoot proven from the clean faces is excused |
| 3 | Level membership | Fixed | A cap goes to the level its own frame was grouped into. The 86.381 m3 Towers room is whole again |
| 4 | Source identity, collapsed bodies | Fixed | Panel type comes from the clean-stage source map; same types reversed and shuffled. The skins of a collapsed wall move together or not at all |
| 5 | Ranking and capture | Fixed | Walls at 0 and 0.35 m meet at 0.175 m in every order, with or without a far panel. East1/South1 stays apart at capture 0.35 |
| 6 | Cap cover, rigid motion | Fixed | The L notch and the slab hole reach 3.25 m; a 0.90 m lean is covered. Nine-space: see below |
| 7 | Closure contracts | Fixed, except the native edge count | Home keeps 20 rooms in all 16 sewn options, with live handles and one or two owners per face. The nine-space repair is adopted in both orders. Native edges: see Open |

Nine-space chain, captures 0.45, 0.55 and 0.65, 20 poses each (order, translation, mirror, 0.5 to 180 degrees, X tilt 0.05 and 0.15 rad, combined): 9 rooms, equal adjacency, panel types and clean records everywhere. Input vertices return within 1e-13 m, clean outlines within 1.7 um (SAM rounds the planar union to 1 um), volumes within 0.0012 %. `SpaceMatcher` does not match tilted poses, because its level bands follow world Z; there the rooms are compared by geometry.

## Changes since the reviewed head

| Commit | Rule |
|---|---|
| `9ed4ac2`, `2828d5c` | The closed rebuild is adopted when the fallback faces lose rooms or add loose faces. An open cell or a lost room is still refused |
| `747b37c` | Coverage is judged piece by piece, at any width |
| `3be0710` | A cap is normalized to the group of its own level frame |
| `4df4977` | Ranking, pair choice and body movement do not depend on order or on far panels |
| `356227c` | A tilted level is conditioned in its own upright frame |
| `7f52098` | The clean-stage source map decides before any geometric fallback |
| `fb8a856` | Zero-width spikes are removed from clean caps |
| `800ebbc` | Cap cover uses the real polygon, holes included, at the wall's edge |
| `6bbbbac` | Wall ends close only against walls of the same storey |
| `6e0493f` | AutoTune3D may drop the slivers between patches together with the patches |
| `1f488be` | `doubleWallGap` is measured on the walls as drawn; stamped ranges still respect a drawn void |

One test of this PR changed its expected value: in `Snap_ThirdWallCapturedByCollapsedPair...` a collapsed partition now counts as one wall, not two. The 0.6 m allowance in the nine-space coverage check is gone. One strip is named there instead: 7.6 x 0.161 m of roof slab drawn into the double-height West3.

## Rooms against Q4, one by one

| Fixture | Rooms Q4 | Now | Lost | Largest volume change |
|---|---|---|---|---|
| Two-level tilted | 29 | 42 | 0 | 2.97 % |
| Towers, forced managed, band 0 / 0.21 | 24 / 27 | 28 / 30 | 0 | 4.81 % / 8.48 % |
| Whole level flat / tilted | 22 / 22 | same | 0 | 1.31 % / 1.92 % |
| Tilted two spaces | 2 | 2 | 0 | 1.35 % |
| Face3D-home | 20 | 20 | 0 | 0 % |
| Revit-home | 7 | 7 | 0 | 1.25 % |

- Volumes change because slabs and equal walls now meet on their middle plane (OD-2). The 8.48 % is one Towers room, 174.145 to 159.373 m3, now equal to its mirror room.
- One of the 30 Towers rooms at band 0.21 is a 7.98 m3 void drawn between two walls, not a room.
- In nine poses each (order and turns about Z), every fixture above except Towers keeps the same rooms and volumes. Q4 loses or changes rooms on two-level tilted, both whole levels, Home and Revit-home. Towers was compared as stored and reversed.
- Towers, band 0.4: 32, 31 and 31 cells at wall gaps 0, 0.4 and 0.5, in both input orders (Q4 32, 31, 31; reversed 32, 30, 28). The 1.095 and 2.738 m3 cells are now one 7.977 m3 void at gap 0 and are closed at 0.4. The 157.574 m3 cell is now its two rooms, 77.964 and 79.439 m3.
- Test0a: all 12 wall sources are kept and 2 of 3 rooms close (112.561 and 76.613 m3). The third roof ends 0.589 m from its wall, beyond the default reach; all three close with a 0.6 m fill margin.

## Tests before the merge (`660990e`)

| Suite | Result |
|---|---|
| Unit tests | 2055 passed |
| Native, full | 750: 675 passed, 68 failed, 7 not run |
| Same, Q4 code with the same dependencies | 731: 678 passed, 46 failed, 7 not run |
| Same, older SAM and SAM_Solver | No test changes outcome (Towers parameter search not run there) |
| Motion tests in the native suite | 239 passed, 0 failed; 5 machine-local cases do not run |
| Grasshopper | 56 passed without native. With native 64 passed, 4 failed: Towers pins, 28 rooms instead of 24 and two volumes |
| `Compare-NativeBaseline.ps1`, baseline unchanged | 54 changed expectations, 31 known failures now pass, no missing or unlisted test |

18 native tests are new and are added to the inventory. The native CI job is expected to be red until a re-pin.

## The 53 changed expectations

The first failing assertion of each test is classified. **Proposed golden changes, 45. Nothing is re-pinned.**

| Group | Tests | Change |
|---|---|---|
| Slab level on the middle plane | 5: ControlledWorkflow (4), GHParity | 12.24 to 12.20, 18.34 to 18.30 |
| Volumes from the same rule | 11: GoldenMaster (2), PostMergeGuard (4), PR61 (3), ForceManagedTowers (2) | See the room table |
| Equal walls meet halfway | 5: North0ConsolidationFollow | y -2.260 to -2.244. At capture 0.45 the inset-edge message belongs to another wall, East1/South1 |
| One wall instead of a stack or slivers | 4: TurnedAboutZ 45, SharedVertex nine-space (2), OneStepUniform 0.5 | 160 to 159 faces with all 215 sources mapped; 10 to 9 cells; the middle room closes without the repair |
| Other diagnostic, same rooms | 18: Home sewn options (16), CoplanarPostMerge R45, ReportsEveryMergeRevert | The two input orders swap the reason the sew is refused; there is no merge left to revert |
| Better result than the pin | 2: Test0a, WorkflowParity Revit-home | 12 walls instead of 4; workflow B now matches its 7 spaces |

**Open, not proposed for re-pin, 8** (the ninth, the internal-wall test of #114, passes again):

| Tests | Change |
|---|---|
| ConformingFreeEdges as stored, CoplanarPostMerge as stored, InteriorDivider, WorkflowParity home, GoldenMaster flat, PostMergeGuard flat (6) | Native free-edge count, below |
| Shells_ManagedTiltedLevel021 (2) | Sewn volume, below |

Of the tests that already fail on Q4, 14 still fail. Six give the same message. The other eight are outdated pins that now see more rooms or a few more faces, except `Face3DHome_PlaneTargetRebaseline` (native count 0 to 6).

## Open

1. **Native free-edge count (owner decision).** Home 0 to 6, whole level flat 0 to 4, two-level tilted 0 to 8 (band 0) and 7 to 16 (0.21), Towers 2 to 10 (band 0) and 8 to 0 (0.21). The conforming count is 0 in all of these. The native count depends on face order and pose in both builds: over nine poses Q4 gives 0 to 16 on Home and 0 to 26 on two-level tilted. The smallest counter-example is Q4 itself: updating SAM and SAM_Solver moves two-level tilted from 0 to 15, with the same 29 rooms. Since #114 `Create.Spaces` no longer refuses on this count alone, so what is left are the six expectations above. It was not tuned with more face orders (#95), and the count stays the decision input (#102, #103).
2. **Sewn volume.** Two extended slabs overshoot the same wall by amounts 5.8 mm apart, and the 10 mm sewing merges the ends: 0.039 m3 of 606.59 m3 on the tilted level, 0.018 of 113.27 m3 on the flat one. Rooms and adjacency are unchanged; the unsewn rebuild is exact. The existing test allows 0.001 m3.
3. **Two rooms of two-level tilted** near (1.96, -23.6) and (6.07, -23.35) stay open, as on Q4. A wall top between them is stepped; #117 closes both.
4. **As on Q4:** a ramp below 5 degrees within the level band is levelled.
5. **Far from the origin (10 km):** Revit-home gives 8 rooms instead of 7. The Home room selector refuses with an open room.
6. **Home room selector after a plain move** (123.4, -56.7, 7.8): still refused as order-sensitive, 20 rooms in both orders. It publishes the same 20 rooms as stored and turned by 1, 45, 90 and 180 degrees. Q4 publishes them as stored only.

7. **Towers, forced managed, band 0:** spaces refused, see "The two merge findings". The owner decided on 2026-12-24 to repair this in #117, not here.

## Defects found in other repositories

- `Transform3D.GetRotation` axis sign: SAM-BIM/SAM#247, merged.
- `ExtensionSolver` missed walls that meet at a midpoint: SAM-BIM/SAM_Solver#18, merged and tested here.
- Planar `Query.Offset` drops holes and fails silently: SAM-BIM/SAM#248, draft. It needs a separate SAM_OCCT change before it can merge; it is not part of this PR and was not tested here.

## Reproduce

```
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter "FullyQualifiedName~Motion"
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --logger "trx;LogFileName=native.trx"
tools/ci/Compare-NativeBaseline.ps1 -Trx native.trx -Baseline Testing/SAM.OCCT.IntegrationTests/native-test-baseline.json -Inventory Testing/SAM.OCCT.IntegrationTests/native-test-inventory.txt
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release
```

The native library is required (`SAM.Occt.Native.dll` used here: SHA-256 starts `65eada3588c96615`; `SAM.Geometry.OCCT.Solver.dll` of `b14838d` `99d2acf270fe3a04`). APPDATA, TEMP and TMP were private folders, and every managed DLL was compared with the build by hash. Room-by-room outputs are machine-local, in `.work-occt-93-20261222/r2` (`suites/n30`, `suites/nq4`, `out/mo`). The Rhino run and Benchmark1500 of the reviewed head were not repeated.
