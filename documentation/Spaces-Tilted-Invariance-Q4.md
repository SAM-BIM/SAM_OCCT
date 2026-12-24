# Create.Spaces: the same rooms in every panel order and position

PR record. Branch `fix/tilted-spaces-invariance-q4` into `sow/2026-Q4`, from `d3c08a6` (the closeout of #112, #117 and #118).

## Status

Draft, not merged. Tested content SHA: `9779a89`; this record follows as a record-only commit. The final head and the hosted checks
are in the PR description. **Next step: independent review, then the owner's decision.** `PROJECT_PROGRESS.md` waits for the merge.

## Problem

`TowerTilted-S02cavity-panel-input` (machine-local), forced managed at band 0, solves to the same 30 closed rooms with the same
neighbours in nine cases. `Create.Spaces` gave all 30 in two of them, 28 in two and refused five.

| Case | Before | Now | Native / conforming free edges |
|---|---:|---:|---:|
| Stored | 28 | 30 | 0 / 24 |
| Reversed list | 30 | 30 | 0 / 24 |
| Shuffled, seed 41 | 28 | 30 | 0 / 24 |
| Moved (7.3, -4.1, 0) m | refused | 30 | 6 / 24 |
| Z 17° | refused | 30 | 11 / 24 |
| X 20° | refused | 30 | 17 / 24 |
| X 35° | 30 | 30 | 0 / 24 |
| Y 9.4° | refused | 30 | 18 / 24 |
| Y 25° | refused | 30 | 4 / 24 |

The solved cells are not changed by this PR, and neither are the edge counts.

## Causes

**Refusal: the gate compared two different sets of faces.** The solve publishes 336 faces. 330 bound the 30 cells and have no
free edge. The other six are input faces that the solve kept but could not use: five second skins of roofs, 62 mm from the used
one, and a wall 0.21 m beside its room. They touch nothing and lie outside every cell; their 24 sides are the 24
conforming free edges, in every case. The native check looks for free edges in shells only (`ShapeAnalysis_FreeBounds`), so it never
counts such a face: in the stored case it reports 0 with the same six faces. Its 4 to 18 edges come from the order in which it sews
the closed faces. So sewing noise in one count and loose faces in the other added up to a refusal. No leak and no missing partition
was involved.

**Exterior: a second build lost closed rooms.** `CellClassifier` sewed all published faces again, twice in different ways, and
called a cell Exterior when its centre lay outside both results. In the stored case both builds return 28 volumes and 9344.50 of
9567.63 m3; the missing 223.1 m3 are exactly cells 13 and 15. Reversed, both return 30. Which rooms are lost, or fused, changes with
order and position, and at Y 25° one of the builds is invalid. The centres are right: each lies in its own closed cell and in
no other.

The 111.8 m3 volume that the drawing has and the solve does not is another matter. It is still reported as `DrawnVolumeMissing`.

## Change

- **Gate** (`RoomClosure`, new, internal). When the native count is above 0 and the conforming count is too, the conforming count is
  taken again without the detached faces: those that share no edge with another face **and** lie wholly outside every cell. If a cell is
  not closed, every face counts. A face with any part inside a room counts, and so do faces that hang together, as those of a
  leaking room do. The rebuild inside the solve already leaves such faces out (`PublishLeftOut`).
- The faces left out are named in a new `DroppedFace` Warning with their positions.
- **Classification** (`CellClassifier`). A cell that its own faces close, and that holds its own centre and no other cell's, is
  Interior. Any other cell goes through the two envelope builds exactly as before, so Exterior and Unknown still exist. A
  cell below the minimum volume is still a Sliver.

No public signature, Grasshopper component, native code, ABI, tolerance, golden value or baseline entry changes. Nothing is retried and there is
no fallback to the default route. `Solve3D(classifyCells: true)` uses the same classifier.

## Tests

- `RoomClosureTests` (unit, 93 cases; most in five positions and two face orders): loose skins and walls are left out; a face in a
  room, a wall reaching into one, a hanging wall and a room without a roof count; a cell that is open, overlapped or away
  from its centre is not certified.
- `ClassifyCells_EnvelopeBuildLosesAClosedRoomForOneFaceOrder_BothRoomsAreInterior` (native): two rooms, 18 faces. With the old
  rule the stored order fails and two other orders pass.
- `Spaces_TowersManagedWithLooseFacesOutsideTheRooms_EveryRoomBecomesASpace` (native, tracked `whole-level-towers.sam`): Y 9.4° was refused.
- `ClassifyCells_ClosedShellAwayFromItsCentre_StaysExterior` (native): Exterior and Unknown are kept.

## Validation (local, Release, OCCT 8.0.0)

SAM `74c67019` and SAM_Solver `a208875b`, both built fresh, private APPDATA, TEMP and TMP. All loaded SAM libraries came from the private run
folder. SHA-256: `SAM.Occt.Native.dll` 483b6aa2 (built from this branch), `SAM.Geometry.OCCT.Solver.dll` 87ab2831,
`SAM.Analytical.OCCT.Solver.dll` ad6d5a76.

| Suite | Result | Reference |
|---|---|---|
| Unit | 2448 passed | 2355 + 93 new |
| Grasshopper | 71 passed | 71 |
| Native | 900 passed, 14 known failures, 7 not run; **matches the baseline** | 894 + 6 new, 14, 7 |

The same 8 known failures have a changed message as in the reference run. The native suite ran as nine parallel processes.

**Identity of the nine cases**, after the inverse motion and matched by geometry: one-to-one in both directions, every cell closed, no
sample point in two cells, volumes within 0.00524 % (allowed 0.01 %), the same 27 shared panels between the same rooms with areas within
0.001 %. Reversed and X 35° have 227 and 222 panels instead of 303: only faces with one room are divided differently, with the same area
per room. That difference is in the solve and was there before. Stored, reversed and X 20° ran three times in fresh processes with
the same result. The default route gives 31 of 31 on the same three.

**Other models:** 11 models, nine cases, both routes, 198 runs before and after. Only 8 rows change: the seven above and `whole-level-towers`
at Y 9.4° (refused, now 30). Every run now has a space for each cell, among them two-level tilted 44, Home 18, upright Tower 30 and 31.

**Open models:** one panel removed at a time, old against new.

| Model | Runs | Same answer | Refused, now spaces |
|---|---:|---:|---:|
| `AdjacencyCluster-home`, every panel | 106 | 106 (5 refused) | 0 |
| Tilted Tower at X 20°, every fifth panel | 42 | 19 (9 refused) | 23 |

The old gate refused that Tower pose with no panel removed. In the stored position it accepts 21 of the 23. All 9 models
with a free edge on an attached face stay refused in the tilted pose, and also in the stored one.

**Time** of `Create.Spaces`, one process at a time, before / now: stored 6.4 / 5.1 s, reversed 5.9 / 5.7 s, X 20° 6.1 (refused) / 6.6 s. Single
runs.

Reproduce: build SAM, SAM_Solver and SAM_OCCT side by side with a private `APPDATA`, run `build-native.ps1 -SkipVcpkgInstall`, then the
three test projects with `dotnet test -c Release --no-build` and `tools/ci/Compare-NativeBaseline.ps1` as in `TESTING.md`. The nine Tower
cases need the machine-local model. Probe, inputs and results: `SAM-BIM/wt-spaces-inv/work`.

## Risks and limits

- **The gate checks closure, not completeness.** When a deleted panel opens a room and only detached walls are left of it, the other rooms
  get spaces. The old gate did this too when its native count was 0, without a message. Now the Warning gives the positions; when the native
  count is 0 there is still none. No sound rule was found that tells such a wall from the 14 m2 wall that must be accepted here.
- **The native count still decides first.** With 0 native edges a genuinely open model passes, and that count depends on position. One
  model of the open-model check (panel 130 removed) is accepted at X 20° and refused as stored, before and after this PR.
- `Spaces_SixRoomsWithTwoDrawingFaults_Finishes` (#118) may no longer reach the envelope build that used to hang, because closed cells do
  not need it. The two `ClassifyCells` tests of #118 pass cells without shells and still do.
- The #93 outline tolerance and the recovery of missing rooms are not part of this PR.

## Files

`RoomClosure.cs` (new), `Create/Spaces.cs`, `CellClassifier.cs`, `CellRole.cs` (comments), `OcctEdgeConformity.cs` (internal overload),
`RoomClosureTests.cs` (new), `CellClassificationIntegrationTests.cs`, `CreateSpacesIntegrationTests.cs`, `native-test-inventory.txt` (6 new ids),
`TESTING.md`, this record.
