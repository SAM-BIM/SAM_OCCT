# Create.Spaces closure gate: ignore noise in the native edge count

PR record. Branch `claude/spaces-edge-count-gate-q4` into `sow/2026-Q4`, from Q4 `6db7e60` (the #111 closeout). It
contains no commit of #105, #112 or #113.

## Status

Draft, not merged. Tested content SHA: `b051d6e`; this record follows as a record-only commit. The final head and the
hosted checks are in the PR description.

**Owner decision.** This narrows OD-A of [#103](https://github.com/SAM-BIM/SAM_OCCT/pull/103) ("the native count stays the
solver decision input") for one consumer, the closure gate of `Create.Spaces`. The owner approved the rule by starting this
task (22 December 2026, relayed by the session that made the diagnosis). Every solver decision (AutoTune, raw adoption,
rebuild and merge gates, `IsRegressionOf`, ParameterDiscovery) still reads the native count.

## Problem

`CreateSpacesIntegrationTests.Spaces_TwoLevelTiltedManagedPath_CreatesSpacesNowThatThePostMergeKeepsEveryCell` passes with
SAM_Solver `fd63b46` and fails with `a208875b` (since SAM-BIM/SAM_Solver#18), so the hosted native check is red on Q4
content. The gate refused spaces whenever the native naked-edge count was above 0. That count sews the faces in list order, so
rounding and order move it on a building that does not change:

| `two-level-tilted`, managed | Solver | Cells | Volume (m3) | Native | Conforming |
| --- | --- | --- | --- | --- | --- |
| as stored | `fd63b46` | 29 | 4711.578 | 0 | 0 |
| as stored | `a208875b` | 29 | 4711.578 | 4 | 0 |
| moved 1 m | either | 29 | 4711.578 | 11 | 0 |
| panels reversed | `fd63b46` / `a208875b` | 28 | 4105.073 | 26 / 12 | 0 |

The 28 cells of the reversed order are the known order dependence of Clean3D (#93), not part of this change.

## Change

- `Create.ShouldRefuseSpaces(nakedEdgeCount, conformingFreeEdgeCount)` (new overload) refuses when the native count is above
  0 **and** the conforming count is not 0. A conforming count of -1 (not measured) still refuses. The one-argument overload
  stays and means "conforming count unknown", so it behaves as before.
- `Create.Spaces` passes `report.Signature.ConformingFreeEdgeCount`. The solver measures both counts on the same published
  faces with the same options.
- When the native count is ignored, a `NakedEdge` Info records it. The refusal text is unchanged.
- The conforming count never refuses on its own. It also counts loose retained faces that bound no room, so it would refuse
  good raw results (`whole-level-flat` 64, `whole-level-towers` 92, both with every room closed).

Files: `Create/Spaces.cs`; comments in `ClosureSignature3D.cs` and `Panel3DSnapSolver.cs`; `CreateSpacesTests.cs`,
`CreateSpacesIntegrationTests.cs`, `native-test-inventory.txt` (2 new ids); `TESTING.md`. Tolerances, golden values,
`native-test-baseline.json` and the assertions of existing tests are unchanged.

## Tests

- Unit (`CreateSpacesTests`, 12 new cases): native count with conforming 0, both present, conforming unknown, and native 0
  with any conforming count.
- `Spaces_TwoLevelTiltedMovedManagedPath_CreatesSpacesWhenOnlyTheNativeCountReportsEdges`: the same building moved 1 m, which
  the old rule refuses with both solvers.
- `Spaces_InternalWallRemoved_IsStillRefused`: a genuinely open model. `AdjacencyCluster-home` without one short internal wall
  leaves the next wall hanging with a free edge where the removed wall met it (native 4, conforming 3, 17 cells). It is
  refused before and after the change. This restores an end-to-end refusal test, which Q4 had lost with #101.

Test first: with the old rule behind the new overload, the 3 "conforming 0" unit cases and the moved-building test failed
(both solvers), and so did the target test with `a208875b`.

## Effect on the fixtures

Models that Q4 refuses and that now get spaces (`a208875b`, managed route):

| Fixture | Native | Conforming | Cells | Spaces |
| --- | --- | --- | --- | --- |
| two-level-tilted | 4 | 0 | 29 | 29 |
| House-TwoStorey-23panels | 21 | 0 | 11 | 11 |
| Revit-home-solved-july-105panels | 4 | 0 | 10 | 10 |
| whole-level-towers | 2 | 0 | 24 | 24 |

`Revit-home-panels` (native 8, conforming 55) stays refused with `a208875b`; with `fd63b46` (9 and 0) it now gets 7 spaces.

On the default route, House-TwoStorey falls back to the managed route, so it also changes from refused to its 11 spaces (both
solvers), and `Revit-home-panels` follows its managed result. The other fixtures checked are unchanged: whole-level-flat,
whole-level-tilted, tilted-two-spaces, AdjacencyCluster-home, Face3D-home, three-spaces and
Revit-home-solved-current-131panels.

## Limits

- **The gate checks closure, not completeness.** If the solve itself loses a room and publishes the rest closed, no free edge
  remains and the gate passes. Forced-managed towers is one case: 24 of the 32 rooms of the default route. The old rule did
  not detect this either; it refused some of these models by chance. A sweep removed each of 90 panels of
  `AdjacencyCluster-home` in turn (18 rooms, 601.301 m3, `a208875b`). With 17 cells left, an unchanged total volume means
  that two rooms merged, which is correct; a smaller volume means that a room was lost.

  | Gate | All 18 rooms | 2 rooms merged | Room lost |
  | --- | --- | --- | --- |
  | Accepted on Q4 and now | 9 | 13 | 41 |
  | Refused on Q4, accepted now (conforming 0) | 0 | 13 | 8 |
  | Refused on Q4 and now (conforming above 0) | 0 | 3 | 3 |

  For 10 of the 21 newly accepted cases, the native count is 0 when the same panels are reversed or moved 1 m, so Q4 accepts
  them there. A completeness check would be a separate change.
- The conforming count has the limits recorded in [Order-Independent-Free-Edges-Q4.md](Order-Independent-Free-Edges-Q4.md):
  transitive clustering at the sewing tolerance, and a duplicate face can hide a gap.

## Validation

Local Release builds of Q4 `6db7e60` and `b051d6e`, 22 December 2026, against SAM `74c67019`. Both SAM_Solver versions were
run on the same SAM_OCCT build by swapping `SAM.Analytical.Solver.dll` and `SAM.Geometry.Solver.dll`. The native bridge was
built from the OCCT 8.0.0 vc14-64 SDK (sha256 `d639fa04...`). `tools/ci/Compare-NativeBaseline.ps1` compared each run.

| Full native suite | `a208875b` (hosted) | `fd63b46` |
| --- | --- | --- |
| Q4 | 678 passed, 46 failed, 7 not run: 1 new failure (the target test) | 679 / 45 / 7 |
| This PR | 681 / 45 / 7, **matches the baseline** | 681 / 45 / 7, **matches the baseline** |

By test name and message, the only differences from Q4 are the target test (failed to passed, `a208875b`) and the two new
tests (passed). The 45 failures are the known entries of the baseline. Unit tests: 1,894/1,894 (Q4 1,882/1,882). The
Grasshopper tests were not run; no Grasshopper component calls `Create.Spaces`.

Reproduce: put SAM, SAM_Solver and SAM_OCCT side by side. Redirect `APPDATA`, `USERPROFILE` and `TEMP` to a private folder, and
copy `SAM/files/resources` to `<private profile>/Documents/SAM/resources`; without them 10 unrelated tests fail. Build the
two test projects in Release, run `build-native.ps1` with the SDK paths, then:

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release --no-build
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --no-build --logger "trx;LogFileName=native.trx" --results-directory TestResults
./tools/ci/Compare-NativeBaseline.ps1 -Trx TestResults/native.trx -Baseline Testing/SAM.OCCT.IntegrationTests/native-test-baseline.json -Inventory Testing/SAM.OCCT.IntegrationTests/native-test-inventory.txt -RequireIssue
```

The TRX files and the count probe are machine-local and temporary; the tables above hold the results.

## Next step

Owner review. Merge this before #113, so that the hosted native check of #113 can go green after a rebase; then #113, then
SAM-BIM/SAM#248. #112 and #113 also edit `native-test-inventory.txt` and `Panel3DSnapSolver.cs`; the overlap here is two
inventory lines and one comment. After the merge, add the `PROJECT_PROGRESS.md` closeout on `sow/2026-Q4`.
