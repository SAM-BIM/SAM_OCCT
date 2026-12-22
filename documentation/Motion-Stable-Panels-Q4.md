# Motion-stable Clean3D and Extend3D (issue #93)

Status: draft PR from `claude/93-motion-stable-panels-q4` into `sow/2026-Q4` (branched at `6db7e60`). Tested content: `617d7b6`. Not merged. Golden values are not re-pinned.

## Root cause

The managed stages chose between equally good candidates by something other than the building:

1. **Ties decided by noise.** Which skin, cap or wall leads a group was decided by exact comparison of areas and weights, then by input order or world coordinates. Turning a model changes the last digit of an area, and with it the choice.
2. **World-axis boxes.** Extend3D asked "which cap covers this wall" and "how far to the next edge" with world bounding boxes. A box grows when a building is turned.
3. **Elevation from the world origin.** The order of tilted level frames changed when a model was moved.

## Changes

| Where | Rule |
|---|---|
| `TieBreak` (new) | Ranks within a tolerance; ties go by position relative to the model centroid, then source index |
| `SnapOpposedPartitions` | Two congruent skins collapse onto their midplane (OD-2) and then move as one body, counted as two skins |
| `LevelFrame` | Level distance is measured from a collapsed slab's nearest authored skin, not its midplane |
| `Extend3D` / `SnappedPanel` | Cap cover, outward growth and edge distance use the real outline in the wall's own frame |
| `DragAbuttingCapEdges` | A floor lowered by a slab collapse still follows the wall it was authored under |
| `ResolveStage` | Re-ordered faces keep their native corner ring, which the shared-vertex repair needs |
| `OcctUnderSplitGuard`, `FaceCoverage` | Overshoot strips up to 0.1 m inside a room are not a missing partition; a cell under 1e-9 m3 is invalid |

## Results against Q4

| Check | Result |
|---|---|
| Unit tests | 1953 passed, 0 failed |
| Motion tests in the native suite | 200 passed, 0 failed (Q4 fails 31 of them). Five machine-local cases do not run in either |
| Reversed input, 45 degrees, 10 km; 9 fixtures | Same rooms, except Revit-home at 10 km (8 rooms instead of 7; Q4 fails the same way) |
| Nine-space model, 4 captures | Nine rooms, same volumes in place, reversed and at 45 degrees |
| Grasshopper tests, no native library | 56 passed, 12 skipped |
| Grasshopper tests, with native library | 64 passed, 4 failed (towers golden volumes and counts, listed below) |
| Rhino 9 live, selectors v8 and v9 | 38 of 38 rows identical to Q4 |
| Benchmark1500 | 5.0 s (Q4 7.1 s) |

Rooms compared one by one with Q4. No room is lost on any fixture:

| Fixture | Q4 | Now | Difference |
|---|---|---|---|
| Towers, forced managed | 24 | 27 | Three more rooms |
| Towers, level band 0.21 | 27 | 30 | Two more rooms and a 0.4 m void (11.4 m3) under a raised floor at (22.8, -21.8): review |
| Towers, level band 0.4, wall gap 0 | 32 | 31 | Two slivers gone; a 157.6 m3 cell becomes its two real rooms |
| Towers, level band 0.4, wall gaps 0.4 and 0.5 | 31 | 31 | Same rooms |
| Two-level tilted | 29 | 30 | The 626 m3 upper block is found |
| Whole level flat, whole level tilted, home | 22, 22, 20 | same | Same rooms |

Clean3D, Extend3D, then CreateAdjacencyCluster on the tilted level gives 22 rooms at 0, 1, 45 and 90 degrees. Q4 gives 22, 20, 19 and 22.

The home room selector, Standard method, publishes the same 20 rooms at 1, 45, 90 and 180 degrees. Q4 refuses all of these. It still refuses after the plain move (volumes differ by 3.4 ppm between input orders, limit 1 ppm) and at 10 km (two shells open at 1 micrometre).

## Native suite: 55 expectations change, 31 failures are fixed

Full suite, 731 tests: 655 passed, 69 failed, 7 not run. Q4: 679 passed, 45 failed, 7 not run. Of the 69, 14 also fail on Q4 and 55 are new; those 55 are grouped here. All 31 fixed tests are motion tests. One new test, `ReferenceBounds_RotatedLShape_RejectsActualDisplacementOnly`, is not in these counts; it passes and is added to the CI inventory.

| Group | Tests | Why |
|---|---|---|
| Slab level moves to the midplane | 5 datum tests, volumes in GoldenMaster, PostMergeGuard, PR61, TowersResidual, North0 | 12.24 becomes 12.20, 18.34 becomes 18.30 |
| Towers slivers gone, merged cell split | PR61 gap 0, BucketLever, OptimalConfig, Tuning04, TurnedAboutZ (160 to 158 in place and turned) | Better result than the pin |
| Home face order | 16 `Shells_SewnFace3DHome`, ConformingFreeEdges, CoplanarPostMerge, InteriorDivider, WorkflowParity home | Same 20 rooms; 163 faces instead of 160, other diagnostics, 16 native naked edges with 0 conforming free edges |
| Test0a | 1 | 12 walls survive instead of 4 |
| Nine-space selector | 3 SharedVertex tests | Still withheld, for a different reason; the two slivers are gone |
| Nine-space capture | CaptureAboveEveryPairGap 0.55 and 0.65 | The pair now closes in an earlier stage |
| **Owner decision** | East1/South1 at capture 0.35 | See below |

The advisory native CI job is expected to be red until the re-pin: it reports the changed expectations as new failures, and the fixed motion tests as known failures that now pass. `native-test-baseline.json` changes in the same re-pin commit; an added baseline entry needs the owner's `native-baseline-approved` label.

## For the owner

- **East1/South1.** The outer skins are 0.428 m apart with two more skins between them. At capture 0.35 the band now closes through the middle skins. The test requires the pair to stay apart; Q4 leaves a 7.5 m3 sliver there.
- **Nine-space coverage contract changed.** It now accepts cap overshoot strips up to 0.6 m wide. The North roof slab ends 0.55 m inside West3 in the fix; the check samples one point per uncovered piece, so whether it was reported depended on where that point fell.
- `Standard_HomeMotion` now compares room geometry. It compared the room marker, which moves inside an unchanged room.
- Re-pinning is one separate commit after approval (OD-3).

## Follow-ups, not part of this change

- The consolidation rebuild is adopted by native naked-edge count, which depends on presentation. It leaves 99 conforming free edges on two-level tilted.
- Revit-home at 10 km from the origin.
- Room markers derived from world-axis boxes.

## Next step

The owner reviews the points above and the 55 expectations. Then: one re-pin commit with the baseline update, final CI, and the decision on closing #93.

## Reproduce

```
dotnet test Testing/SAM.OCCT.UnitTests
dotnet test Testing/SAM.OCCT.IntegrationTests --filter "FullyQualifiedName~Motion"
dotnet test Testing/SAM.OCCT.GrasshopperTests
```

Integration tests need the native library. Room-by-room comparisons and the Rhino runs are machine-local, in `.work-occt-93-20261222` (`pr`, `suites/F3`, `gh`). Tested content: `617d7b6`; later commits do not change product or test code.
