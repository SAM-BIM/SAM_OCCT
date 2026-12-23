# Solve3D: warn when a drawn volume is missing or merged

PR record. SAM-BIM/SAM_OCCT PR 116, branch `claude/drawn-room-check-q4` into `sow/2026-Q4`, from Q4 `9dac14c` (the closeout of
PR 113). It contains no commit of PR 112 or 115.

## Status

Draft, not merged. Tested content SHA: `eef3ac7`; this record follows as a record-only commit. The final head and the hosted
checks are in the PR description. On 23 December 2026 the owner approved this diagnostic as the first of a planned sequence, asked
for the existing `SpaceMatcher`, `ExpectedSpaceSet` and `ValidateSpaces` to be reused, and limited it to warnings.

## Problem

A managed solve can lose or merge rooms and still report zero conforming free edges, because the rooms that remain are closed.
`Create.Spaces` then accepts the result. The limits section of
[Spaces-Closure-Gate-Noise-Q4.md](Spaces-Closure-Gate-Noise-Q4.md) records this gap.

`SAMOCCT.ValidateSpaces` finds such rooms, but only when the user supplies the expected Spaces, and `Solve3D` gets panels only.

## Change

After a managed solve, `DrawnVolumeCheck` compares the result with the closed volumes of the input as drawn. These are the cells of
the raw attempt. `ForceManagedPipeline` skips that attempt, so one raw build is added there.

| Diagnostic | Severity | Meaning |
| --- | --- | --- |
| `DrawnVolumeMissing` | Warning | No room of the result holds the volume |
| `DrawnVolumesMerged` | Warning | One room of the result holds two or more volumes |
| `DrawnVolumeConsolidated` | Info | Stage A put two facing sides that enclose most of the volume on one plane: the settings closed it |
| `DrawnVolumeAmbiguous` | Info | The volume is not in the result as drawn, but nothing shows that a room was lost |

Each is one message per solve with volumes and positions, up to 10 named and the rest counted. `Create.Spaces` and the Standard
room workflow pass the two Warnings on. Spaces are still created. No refusal, geometry, tolerance, golden value,
`native-test-baseline.json` entry or Grasshopper definition changes.

### Decisions

- **Reuse.** Every drawn volume gets a marker Space; `ExpectedSpaceSet` and `SpaceMatcher` do the matching. The first version of
  this PR had a matcher of its own, which gave the same missing and merged volumes on every fixture. It is removed.
- **A closed volume is a candidate, not an intended thermal space.** Codes and messages say "volume". Spaces that the user
  declares stay the job of `SAMOCCT.ValidateSpaces`.
- **Ambiguous, by size:** the facing sides are no farther apart than their own bucket size, but Stage A did not join them. A cavity, a
  shaft and a small room look the same. This uses the user's settings, not a new size limit. Towers S-02 (2.0 m3, 0.11 m wide,
  ruled a partition cavity by the owner) moves from the Warning to this Info.
- **Ambiguous, by position:** one marker cannot tell a lost room from one whose wall moved past the marker. Its answer must hold
  for two thirds of the points spread through the volume.
- **The matcher's level results are not used.** `IncorrectlyBounded` and `Split` compare with horizontal storeys. On tilted models
  they flag almost every surviving room (22 of 22 on whole-level-tilted).

Files: `DrawnVolumeCheck.cs` and `DrawnVolumeCapture.cs` (new), `Panel3DSnapSolver.cs`, `DiagnosticCode.cs`,
`SolverDiagnosticExtensions.cs`, `Modify/Solve.cs`, `Create/Spaces.cs`, `RoomWorkflow.cs`, `TESTING.md`, two new test files,
`native-test-inventory.txt` (9 new ids) and `RecoveryReportTests.cs`. The last one pins the highest diagnostic code: 33 became 37
for the four appended codes. The existing ordinals it pins are unchanged.

## Validation (local, Windows, Release; SAM `74c6701`, SAM_Solver `a208875`)

| Check | Result |
| --- | --- |
| Unit tests | 2017 passed |
| Native integration, branch | 764: 712 passed, 45 failed, 7 not run |
| Native integration, Q4 `9dac14c`, same machine | 755: 703 passed, 45 failed, 7 not run |
| Difference | the 9 new tests pass; no other outcome or message differs |
| Grasshopper tests | 59 passed, 12 skipped; with the native library 71 passed. Same on Q4 |
| Output against Q4 | 60 of 60 identical: coordinates, panel types, cell volumes, edge counts and all other messages |

The 60 runs are 18 fixtures and the two corrected Towers models (machine-local input), each on the default route and forced
managed at `bucketBetweenLevels` 0 and 0.21.

**False positives and room identity**, forced managed, against the models' own Spaces:

| Model | Spaces | Rooms the Spaces show as lost | This check |
| --- | --- | --- | --- |
| AdjacencyCluster-home | 18 | none | quiet |
| House-TwoStorey | 11 | none | quiet |
| Panels-EastSouth-Isolated, 0 and 0.21 | 3 | East1 | names East1, nothing else |
| Panels-9SpacesModel, 0.21 | 9 | East1 | names East1, nothing else |
| Panels-9SpacesModel, 0 | 9 | East1, North1 missing; South1 and South2 merged | names East1 only (see Limits) |

In AdjacencyCluster-home two Spaces share one closed volume already in the drawing, so `ValidateSpaces` calls them merged. The
solve did not cause that, and this check is quiet.

The models without Spaces: Face3D-home, Revit-home-panels, PR49-Test0, PR49-Test0a, three-spaces, tilted-two-spaces,
whole-level-flat and whole-level-tilted are quiet as stored. The two solved Revit models give only the Info for four 0.4 m3
volumes that their stamped buckets close. The rest name lost volumes:

| Model | Missing at 0 | Missing at 0.21 | Conforming free edges |
| --- | --- | --- | --- |
| two-level-tilted (44 drawn) | 15 | 15 | 0, 0 |
| whole-level-towers (32 drawn) | 7, and S-02 ambiguous | 4, and S-02 ambiguous | 0, 0 |
| Towers without S-02 (31 drawn) | 6 | 4 | 0, 0 |
| Tilted Towers without S-02 (31 drawn) | 7 | 4 | 0, 80 |
| PR49-Test2 (44 drawn) | 37 | 37 | 0, 0 |
| PR49-Test1 (2 drawn) | 1 | 1 | 0, 0 |

Each model was also solved with its panels reversed and moved by (7.3, -4.1, 0). Where the messages differ, the solve gave other
cells, or the native build read the drawing itself differently (see Limits). Moved, tilted-two-spaces loses a 609 m3 room that it
keeps in place, and the check names it.

**Cost**, forced managed route, median of three runs, Q4 to branch: Towers 4.4 to 4.7 s, two-level-tilted 9.0 to 9.7 s,
AdjacencyCluster-home 1.6 to 1.9 s. A raw-adopted solve skips the check. A default solve that falls back to the managed route
reuses the raw attempt and pays only for the comparison.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~DrawnVolumeCheck"
```

## Limits

- Only volumes that are closed in the input can be checked. North1, South1 and South2 above have a gap in the drawing, so their
  loss is not reported. `SAMOCCT.ValidateSpaces` with the expected Spaces finds them.
- A lost room no wider than its walls' bucket size is an Info, not a Warning. A very large stamped bucket widens that range.
- The native build of the drawing can depend on panel order. Revit-home-solved-current gives 14 cells as stored and 13 reversed,
  because two rooms are then one cell. The check calls that cell ambiguous.
- The check names the loss, not its cause, and repairs nothing.
- The RoomSkins, Declared, Prepared and Construction workflows are not covered; RoomSkins and Declared have their own room checks.
- Clean3D and Extend3D on their own are not covered, because they build no rooms. Code that calls `Panel3DSnapSolver` directly
  gets no message, because Spaces belong to the analytical layer.

## Next step

Owner review and the hosted checks. Contact repair, bucket changes and baseline changes are separate steps that wait for the
owner. An `expectedSpaces_` input on `SAMOCCT.Solve3D` would allow the same check against declared Spaces in one step; it is not
part of this PR.
