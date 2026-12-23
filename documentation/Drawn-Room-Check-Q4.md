# Solve3D: warn when a drawn volume is missing or merged

PR record. SAM-BIM/SAM_OCCT PR 116, branch `claude/drawn-room-check-q4` into `sow/2026-Q4`, from Q4 `9dac14c` (the closeout of
PR 113). It contains no commit of PR 112 or 115.

## Status

Merge approved by the owner on 23 December 2026, once all checks pass on the updated branch. Tested content SHA: `00e9238`, the merge
of `sow/2026-Q4` with PR 115 (`854e2ff`) into `0f62c82`; this record follows as a documentation-only commit. The final head and the
hosted checks are in the PR description. Two independent reviews (of `eef3ac7` and of `24264a59`, code `be339fa`) asked for changes; see
Review and Second review. On 23 December 2026 the owner approved this diagnostic as the first of a planned sequence, asked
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
| `DrawnVolumeMissing` | Warning | At least two thirds of the volume are in no room of the result. If a part is left, the message says how much |
| `DrawnVolumesMerged` | Warning | One room of the result holds two or more volumes |
| `DrawnVolumeConsolidated` | Info | Stage A put two facing sides that enclose most of the volume on each other, and neither is left where it was drawn: the settings closed it |
| `DrawnVolumeAmbiguous` | Info | The volume is not in the result as drawn, but nothing shows that a room was lost |
| `DrawnVolumeCheckSkipped` | Warning | The check itself failed. The solve and its result are not affected |

Each is one message per solve with volumes and positions, up to 10 named and the rest counted. `Create.Spaces` and the Standard
room workflow pass the Warnings on; `Create.Spaces` also passes the Infos on, each message once. Spaces are still created. No refusal, geometry, tolerance, golden value,
`native-test-baseline.json` entry or Grasshopper definition changes.

### Decisions

- **Reuse.** Every drawn volume gets a marker Space; `ExpectedSpaceSet` and `SpaceMatcher` do the matching. The first version of
  this PR had a matcher of its own, which gave the same missing and merged volumes on every fixture. It is removed.
- **A closed volume is a candidate, not an intended thermal space.** Codes and messages say "volume". Spaces that the user
  declares stay the job of `SAMOCCT.ValidateSpaces`.
- **Ambiguous, by size:** the volume is narrow, the bucket sizes of both facing sides reach across it, but Stage A did not join them. A
  cavity, a shaft and a small room look the same. A bucket counts for a side only when its panels cover two thirds of that side.
  Narrow means no wider than half the side of a square as large as the facing sides, so a 4 x 4 x 3 m room is never narrow,
  whatever its bucket sizes. If the volume is now part of a room, the message gives that room's volume. Towers S-02 (2.0 m3, 0.11 m wide,
  ruled a partition cavity by the owner) moves from the Warning to this Info.
- **Ambiguous, by position:** one marker cannot tell a lost room from one whose wall moved past the marker. So 100 points spread
  through the volume choose the marker: it stands where at least two thirds of them are. The points are an even sequence in the
  volume's own axes, not a grid along the world axes, so turning a model does not change the answer. A volume with fewer than 20
  points is ambiguous.
- **The sample axes are square to each other and start near the volume.** So the points are the same wherever the model stands.
- **A side is every face of the cell that continues in one plane along an edge**, not one face: a wall that meets partitions is one
  side. A step up to the sewing tolerance of the raw build (0.01 m), and never more than half the width of a thin cell, still
  continues. Faces that only touch at a corner, or do not touch, stay separate sides. All questions about a side are asked at
  30 points spread over its whole area, so unequal parts count by area, overlapping parts once and openings not at all.
- **Two sides enclose a volume only where they face each other**, measured at the same points.
- **A join is judged place by place.** Stage A can put the parts of a divided side on different planes. At two thirds of the points of
  both sides, the clean faces of the two sides must lie on each other, with none left where the side was drawn.
- **A failure of the check never costs the solve.** It runs after the solve is complete, and its errors become one Warning.
- **The matcher's level results are not used.** `IncorrectlyBounded` and `Split` compare with horizontal storeys. On tilted models
  they flag almost every surviving room (22 of 22 on whole-level-tilted).

Files: `DrawnVolumeCheck.cs`, `DrawnVolumeCapture.cs` and `SamplePoints.cs` (new), `Panel3DSnapSolver.cs`, `DiagnosticCode.cs`,
`SolverDiagnosticExtensions.cs`, `Modify/Solve.cs`, `Create/Spaces.cs`, `RoomWorkflow.cs`, `TESTING.md`, four new test files,
`native-test-inventory.txt` (34 new ids) and `RecoveryReportTests.cs`. The last one pins the highest diagnostic code: 33 became 38
for the five appended codes. The existing ordinals it pins are unchanged.

## Review

An independent review of `eef3ac7` reproduced five faults and named one risk. Each now has a regression test. The unit
tests failed on `eef3ac7`; the native tests for the single bucket and the double message repeat what the review measured.

| Finding | Now |
| --- | --- |
| A corridor turned by 45 degrees that kept 90 % of its volume was called missing, because all sample points fell on its middle plane | Even points in the volume's own axes. The same answer at 0, 15, 30, 44, 45, 46 and 90 degrees |
| One large bucket on a wall, a floor or a fragment turned a lost room into an Info | Both facing sides must reach and the volume must be narrow |
| Two fragments on one plane were taken for a joined space | Both sides must be on that plane for two thirds of their area and gone from where they were drawn. Clean faces with guessed sources are not used |
| The order of the solved cells chose which of two equal volumes was named | A marker never stands on a boundary. Two equal volumes are both ambiguous |
| `Create.Spaces` gave the same message twice, once as an `AdoptedLevel` Info | Once, with its own code, severity and points |
| An exception in the check could lose a finished solve (not reproduced) | Caught and reported as `DrawnVolumeCheckSkipped`; the native result is released in every case |

One answer differs from what the review proposed: a corridor of which only 20 % is left stays a Warning, with "about 20 % of it is in
a room", because an Info would hide the loss.

## Second review

An independent review of `24264a59` closed five of the six findings and reproduced two new faults. Both causes were confirmed on
`be339fa` before the change. Of the 58 new unit tests and 23 new native tests, 33 and 19 fail there; all pass now. The rest are controls.

| | Far from the origin | Cavity between partitions |
| --- | --- | --- |
| Reproduction | A 10 x 4 m room, level floor, roof falling 10 mm, 119.8 m3; the result keeps the lower 2.4 m (80.1 %) | A 0.15 m cavity between two rooms, 0.2 m buckets, partitions on one side at 2 and 4 m; Stage A leaves one 18 m2 wall |
| Before | X = 0: quiet. 2000 m: Ambiguous. 2350 m: Missing, "about 10 %". 10000 m: no points, position at Z = 11.5 m, and the intact solve is Ambiguous | "72.0 m3 and 2.7 m3 became one room" (Warning) |
| Cause | The longest edge came from the floor, the plane from the roof. The two axes were 0.001 rad off square, and coordinates were taken from the world origin, so points moved by 1 mm for each metre of distance | Each 6 m2 part of the wall encloses 0.9 m3, below half of the volume (1.35 m3), so no facing sides were found |
| Correction | The edge is projected into the plane (`Query.Project`), the third axis is their cross product, and coordinates start at the centre of the box. No tolerance and no point count changed | Sides as described under Decisions |
| Now | Quiet at all four places; 20 % kept is a Warning with "about 20 %", nothing kept is a Warning | Consolidated (Info) |

Two more cases came up while testing the second fault. A wall part drawn 2 to 9 mm out of line gave the same false Warning; it is
now part of the side. With partitions at the same places on *both* walls, Stage A joins the three parts of the cavity on
three planes (x = 0.112, 0.075 and 0), and two of the six rooms do run into each other (24 + 24 to 49.4 m3). That Warning is
right and stays; the cavity is now Consolidated instead of Ambiguous. Changing that solve is outside this PR.

| Tests | Cover |
| --- | --- |
| `DrawnVolumeSamplingTests` | Intact, 80 %, 20 % and nothing kept: at 0, 2000, 2350, 10000 m, negative and national-grid places; turned, tilted and with reversed faces; L and U plans. The points are the same in every place and spread over length, depth and height |
| `DrawnVolumeSideTests` | 1, 2, 3, 4, 5 unequal and 40 parts, on either or both sides, in place, turned, tilted, far away and reversed; openings, concave sides, overlaps, thin cells. Controls: apart, out of reach, one side only, half a side, still where drawn, guessed sources, faces that do not meet or do not face, a real merge. 400 parts per side |
| `DrawnVolumeCheckIntegrationTests` | Both reproductions through forced managed `Solve3D`: the room at 5 places; the cavity in 15 variants; a cavity that survives; the merge described above |

The probes of the first review (pose, edge, order) and the July and undivided-wall probes give the same output as before.
A sweep of 3600 comparisons (4 roof slopes, 15 poses, both face orders, 5 places, 6 kept shares) has 0 wrong answers; `be339fa` had 760.

## Validation (local, code `0f62c82`, Windows, Release; SAM `74c6701`, SAM_Solver `a208875`)

| Check | Result |
| --- | --- |
| Unit tests | 2094 passed |
| Native integration, branch | 789: 737 passed, 45 failed, 7 not run |
| Native integration, Q4 `9dac14c`, same machine | 755: 703 passed, 45 failed, 7 not run |
| Difference | the 34 new tests pass; no other outcome or message differs, and the baseline check passes |
| With PR 115 merged in (`00e9238`) | 2105 unit tests passed; native 852: 800 passed, the same 45 failed, 7 not run; Grasshopper unchanged |
| Grasshopper tests | 59 passed, 12 skipped; with the native library 71 passed. Same on Q4 |
| Output against Q4 | 60 of 60 identical: coordinates, panel types, cell volumes, edge counts and all other messages |

All messages of this check on these 60 runs are also the same as at `24264a59`. The 60 runs are 18 fixtures and the two corrected Towers models (machine-local input), each on the default route and forced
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

**Cost**, forced managed route, median of three runs after a warm-up, the versions side by side on one machine:

| Model | Q4 | `24264a59` | Now |
| --- | --- | --- | --- |
| Towers | 5.16 s | 5.24 s | 5.36 s |
| two-level-tilted | 10.04 s | 10.32 s | 10.48 s |
| AdjacencyCluster-home | 1.49 s | 1.67 s | 1.79 s |
| Cavity, 12 parts on one side | 0.37 s | 0.42 s | 0.41 s |

The runs of one version spread by more than the difference between the last two columns. The questions about one cell take 0.6 ms
with whole sides, 9 ms with 100 parts per side and 39 ms with 400. No boolean operation is used. A raw-adopted solve skips the check.
A default solve that falls back to the managed route reuses the raw attempt and pays only for the comparison.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~DrawnVolumeCheck"
```

## Limits

- Only volumes that are closed in the input can be checked. North1, South1 and South2 above have a gap in the drawing, so their
  loss is not reported. `SAMOCCT.ValidateSpaces` with the expected Spaces finds them.
- A lost room that is narrow and no wider than the bucket size of both facing sides is an Info, not a Warning. A low, wide room
  with large buckets stamped on both its floor and its ceiling is such a case.
- The kept share is an estimate from 100 points. Against the exact share of a volume cut by one plane it is off by up to 2.5 points
  near one third and two thirds, and by about 5 near one half. So a volume that keeps 31 to 36 % can be a Warning in one position
  and an Info in another. A finer estimate near the limit would narrow this band, not remove it.
- With fewer than 20 points inside (for example a 10 m U with 50 mm legs) an intact volume also gets the Info. Its text then
  says that it could not be compared, but starts with "not in the result as drawn".
- A volume counts as divided, not lost, when it makes up most of the *drawn* volume in the rooms that hold it. The rest of those rooms
  is not looked at: a 120 m3 room split between two 1260 m3 rooms that were not closed in the drawing is quiet.
- Two walls in one plane that do not meet are separate sides. A cavity whose wall is interrupted that way can still be a Warning.
- The native build of the drawing can depend on panel order and position. In 4 of 32 variants of the cavity model it gives the cavity and its
  neighbours as one cell, so there is nothing to compare and the check is quiet. Revit-home-solved-current gives 14 cells as stored and 13 reversed,
  because two rooms are then one cell. The check calls that cell ambiguous. Revit-home-solved-july reversed gives one 0.4 m3 cell
  with a side that is too long, so one of its four closed spaces is ambiguous instead of consolidated.
- The check gives position and volume, not a room name. The input panels do not say which room they belong to.
- The check names the loss, not its cause, and repairs nothing.
- The RoomSkins, Declared, Prepared, Construction and Snapped workflows are not covered, also when Auto ends in one of them; RoomSkins and Declared have their own room checks.
- If the native resolve fails, the solve returns before the check, with zero cells and `nativeResolved=False`.
- Clean3D and Extend3D on their own are not covered, because they build no rooms. Code that calls `Panel3DSnapSolver` directly
  gets no message, because Spaces belong to the analytical layer.

## Next step

Merge after the hosted checks. Contact repair, bucket changes and baseline changes are separate steps that wait for the
owner. An `expectedSpaces_` input on `SAMOCCT.Solve3D` would allow the same check against declared Spaces in one step; it is not
part of this PR.
