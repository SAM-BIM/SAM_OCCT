# Two entry points: documentation and chain tests (Q4)

Plan items PR5 (documentation) and PR6 (Generic chain tests), delivered as one PR.
Base `sow/2026-Q4`, branch `claude/room-workflow-docs-q4`, started from `02b40b2`.

## Status

Implemented and locally validated. Awaiting owner review. No production code changes.

## Work completed

- `README.md`: the two entry points (`SAMOCCT.SolveRooms`, `SAMOCCT.CreateAdjacencyClusterByShells`),
  a component reference grouped as entry points, fix tools, advanced/legacy and geometry toolkit,
  hidden and voluntary ports, how the cluster is built, tolerances.
- `docs/Modeling-Guide.md`: rebuilt around the two entry points; new `ValidateSpaces` section;
  legacy and controlled 3D workflows moved to the end; corrected `MergeSmallSpaces` and `minArea_` text.
- `documentation/ReviewRoomSkinGaps.md`: which gaps are candidates, use with `SolveRooms`,
  and that "no candidates" does not prove closure.
- `GenericChainIntegrationTests.cs` (23 native cases) and `GenericChainComponentTests.cs`
  (3 Grasshopper cases) run the chain on the three Generic fixtures in `Fixtures/RoomSkins`
  (LShape, NarrowShaft, SplitLevels).
- `SAM.OCCT.GrasshopperTests.csproj` copies those fixtures; `native-test-inventory.txt` gains 23 ids.

## Decisions and assumptions

- Documentation statements were checked against the code merged by PR 125 and PR 126, not the plan text.
- Expected rooms (names and points) are built in code. The points were read from the machine-local
  `reference.sam` evaluator files, which are not committed.
- The sliver and split-wall cases are synthetic; on the unchanged fixtures the merge tools do nothing.

## Validation

Local, Windows, on the test content of this PR over `02b40b2` (only documentation changed afterwards).

| Run | Result |
| --- | --- |
| `SAM.OCCT.UnitTests`, all | 2544 passed, 0 failed |
| `SAM.OCCT.GrasshopperTests`, all | 88 passed, 0 failed, 0 skipped |
| `SAM.OCCT.IntegrationTests`, focused filter below | 133 passed, 0 failed |
| `Compare-NativeBaseline.ps1 -Partial` on that run | matches baseline |

Filter: `GenericChain|OutlinePanelTypeIntegrationTests|RoomSmallPieceIntegrationTests|OpenRoomCheckIntegrationTests|ValidateSpacesSlopedRoof|AdjacencyClusterMeshInput`
(each as `FullyQualifiedName~<term>`).

Prerequisites on another machine: sibling `SAM` (`sow/2026-Q4`, tested at `74c670199`) and `SAM_Solver`
(tested at `a208875`) built; the native OCCT DLLs in `build/`. Build and run with `APPDATA` and
`USERPROFILE` redirected to a scratch profile holding a copy of `Documents\SAM\resources`, keeping
`NUGET_PACKAGES` and `DOTNET_CLI_HOME` real, then `dotnet test <project> --no-build`.
In a `.claude/worktrees` checkout the sibling `HintPath`s do not resolve; the local run added the
sibling `build` folders to `AssemblySearchPaths` with an uncommitted props file.

## Not done, limitations

- The full integration suite was not run locally; CI runs it.
- CI does not run `SAM.OCCT.GrasshopperTests`.
- Nothing was checked on a live Grasshopper canvas.
- A mixed pitched and flat model can still make `ValidateSpaces` misreport a flat room
  (`ValidateSpaces-Sloped-Roof-Q4.md`); documented, not fixed.
- The README's `sow/2026-Q2` badge and submodule wording are stale and were left unchanged.

## Next step

Owner review of the PR, then merge into `sow/2026-Q4` and add the closeout to `PROJECT_PROGRESS.md`.
