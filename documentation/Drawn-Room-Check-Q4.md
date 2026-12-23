# Solve3D: warn when a drawn room is missing or joined

PR record. Branch `claude/drawn-room-check-q4` into `sow/2026-Q4`, from Q4 `9dac14c` (the #113 closeout). It contains no commit
of #112 or #115.

## Status

Draft, not merged. Tested content SHA: `bbe4a55`; this record follows as a record-only commit. The final head and the hosted
checks are in the PR description. The owner approved this step on 23 December 2026 as the first of a planned sequence, as a
warning and not a refusal.

## Problem

A managed solve can lose or join rooms and still report zero conforming free edges, because the rooms that remain are closed.
`Create.Spaces` then accepts the result. The limits section of
[Spaces-Closure-Gate-Noise-Q4.md](Spaces-Closure-Gate-Noise-Q4.md) records this gap. On Q4 `9dac14c`, forced managed route:

| Model | `bucketBetweenLevels` | Rooms drawn | Missing | Conforming free edges |
| --- | --- | --- | --- | --- |
| two-level-tilted | 0 and 0.21 | 44 | 15 | 0 |
| whole-level-towers | 0 | 32 | 8 | 0 |
| whole-level-towers | 0.21 | 32 | 5 | 0 |

## Change

- After a managed solve, `DrawnRoomCheck` compares the result with the closed cells of the input as drawn. These are the cells of
  the raw attempt. `ForceManagedPipeline` skips that attempt, so one raw build is added there.
- A drawn room belongs to the solved cell that holds most of its interior points, so walls moved by the capture settings raise
  nothing. Drawn cells below `MinCellVolume` are ignored.
- **`DrawnRoomLost`** (Warning): no solved cell holds the room. **`DrawnRoomsJoined`** (Warning): one solved cell holds two or
  more. Each is one message per solve with volumes and positions, up to 10 named, the rest counted.
- **`DrawnSpaceClosed`** (Info, shown at Summary): the space is gone and Stage A put two facing sides that enclose most of it on
  one plane. The settings asked for that. Narrowness alone is not accepted as a reason.
- `Create.Spaces` and the Standard room workflow pass the two Warnings on. Spaces are still created.

Diagnostics only. No tolerance, golden value, `native-test-baseline.json` entry or Grasshopper definition changes.

Files: `DrawnRoomCheck.cs` (new), `Panel3DSnapSolver.cs`, `DiagnosticCode.cs`, `SolverDiagnosticExtensions.cs`,
`Create/Spaces.cs`, `RoomWorkflow.cs`, `TESTING.md`, two new test files, `native-test-inventory.txt` (8 new ids) and
`RecoveryReportTests.cs`. The last one pins the highest diagnostic code: 33 became 36 for the three appended codes. The
existing ordinals it pins are unchanged.

## Validation (local, Windows, Release; SAM `74c6701`, SAM_Solver `a208875`)

| Check | Result |
| --- | --- |
| Unit tests | 2008 passed |
| Native integration, branch | 763: 711 passed, 45 failed, 7 not run |
| Native integration, Q4 `9dac14c`, same machine | 755: 703 passed, 45 failed, 7 not run |
| Difference | the 8 new tests pass; no other outcome or message differs |
| Grasshopper tests | 59 passed, 12 skipped; with the native library 71 passed. Same on Q4 |
| Output against Q4 | 42 of 42 identical: coordinates, panel types, cell volumes, edge counts and all other lines |
| Named rooms against a separate probe | same rooms in every forced managed run |

The 42 runs are the 12 fixtures and the two corrected Towers models (machine-local input), each on the default route and forced
managed at `bucketBetweenLevels` 0 and 0.21. The 45 failures are the same tests with the same messages as on Q4.

No warning is raised for AdjacencyCluster-home, Face3D-home, House-TwoStorey, Revit-home-panels, three-spaces,
tilted-two-spaces, whole-level-flat or whole-level-tilted, which keep every drawn room. The two solved Revit models give only the
Info, for four drawn 0.4 m3 spaces that their stamped 0.40 m buckets close.

Cost, forced managed route, median of three runs, Q4 to branch: Towers 5.6 to 5.9 s, two-level-tilted 11.6 to 12.6 s,
AdjacencyCluster-home 1.6 to 2.2 s. A raw-adopted solve skips the check. A default solve that falls back to the managed route
reuses the raw attempt and pays only for the comparison.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~DrawnRoomCheck"
```

## Limits

- Only rooms that are closed in the input can be checked. A room with a gap in the drawing has no drawn cell, so its loss is not
  reported.
- Every closed cell counts as a drawn room, including a shaft or cavity such as Towers S-02 (2.0 m3).
- The check names the loss, not its cause, and repairs nothing.
- The RoomSkins, Declared, Prepared and Construction workflows are not covered; RoomSkins and Declared have their own room checks.
- Clean3D and Extend3D on their own are not covered, because they build no rooms.

## Next step

Owner review and the hosted checks. After merge, the planned follow-up is to find why rooms are lost and restore only contact
that the drawing proves.
