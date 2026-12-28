# SolveRooms: keep small boundary pieces

[Draft #122](https://github.com/SAM-BIM/SAM_OCCT/pull/122) into `sow/2026-Q4` at `e7acf70`. Not merged: no merge approval yet. Tested content: `0398136` (`4c4b1ab` plus the review fix; record-only commits follow). Final head and hosted checks are in the PR description.

## Problem

The native build can cut a room face into a very small piece. `FinishRooms` then lost every panel below 0.001 m² (the `minArea` default of `Create.AdjacencyCluster`), so the room had a hole and the whole model was refused with "lost its enclosure" or "lost its unique interior point". It happens when a flat level passes very close to a sloped edge, or when flat neighbours differ by less than about 0.25 mm. The two new native cases gave no rooms before the change.

## Change

All in `SAM.Analytical.OCCT.Solver`, on the closed-skin (RoomSkins) route:

1. `FinishRooms` builds with every piece. If no piece is below 0.001 m² the result is the same as before. If small pieces exist, the old build without them is tried next, also when they made the full build fail. If it passes, the old result is returned.
2. A small piece at least 1 mm wide is a real step. It is kept and nothing moves.
3. A small piece narrower than 1 mm, or a build that fails, comes from faces that miss each other. `SmallPieceWeld` puts faces within 1 mm of one plane on the plane of the largest one and solves each corner again from its planes. The aligned rooms must pass every existing check. A Warning gives the largest corner movement.
4. A narrow piece of floor or ceiling that remains is an uneven surface. The model is refused with a message.
5. A `bucketBetweenLevels_` merge starts from the same aligned rooms. Source panels take the aligned height, so `Weight` and `MaxExtend` are still found.

The limits are the existing `Tolerance.MacroDistance` (1 mm, 0.001 m²) and `Tolerance.Distance`. No global tolerance, other caller of `Create.AdjacencyCluster`, Clean3D, Extend3D, native code, `RecoverPolygonalSkins.cs`, `RecoverDeclaredPanels.cs` or panel typing is changed.

Point 5 fixes a fault found while testing this change: seeds 12 and 47 first moved panels stamped `MaxExtend 0` in a merge (79 mm in seed 12). They now stay, and a native test covers it.

The review of `1a23145` found that the old build was tried only when the full build passed. `0398136` closes that gap. A search over 45 small cases (steps, eaves and floor drops from 2e-7 to 2e-4 m beside a three- or four-room group) found none where it changed the outcome, so there is no separate test for it. When everything fails, the message is that of the full build. Without small pieces both builds are the same, so models that fail for other reasons get no extra old-route build.

## Results

232 random models (`random2`, seeds 1-132 and 1001-1100), same seeds before and after:

| | Before | After |
| --- | ---: | ---: |
| Models without rooms at bucket 0 | 119 | 39 |
| Models solved before that now have no rooms | – | 0 |
| Merges refused because a room was lost (0.21 and 0.37 m) | 20 | 0 |
| Merged runs | 156 | 303 |

One seed flips between runs of the old code, so the earlier review counted 118. The old and new code also share rare run-to-run differences in seed 115.

- **Already solved models.** 51 runs on 17 saved models at 0, 0.21 and 0.37 m give the same report: rooms, shared pairs, levels and volumes. That includes the three Generic models. Tower and TowerTilted keep 31 closed rooms, 23 shared walls and 10 slab pairs, with 11 lower levels at 0 and 1 at 0.37 m. Of 114 random models solved before and compared by exact panel geometry at bucket 0, 112 were identical in the first pass and the other two matched on repeat.
- **80 newly solved models**, read from panel polygons and the owner table without the solver's own checks: all rooms closed, no overlaps, every flat room has exactly one floor level and one ceiling level. No neighbour pair is wrong. 19 of the 80 leave walls unshared where rooms face each other over less than 55 % of the smaller wall. That is the existing matching rule, and already solved models show it too.
- **Repeat with the review fix, bucket 0:** the same counts and checks, 39 without rooms and none lost. The merge rows above are from `4c4b1ab` and were not repeated.
- **Rhino 9**, complete private Release build, not installed: Tower and TowerTilted give 31 rooms, 23 shared walls and 10 slab panels, with 11 lower levels at 0 and 1 at 0.37 m, and no component errors.
- **After a merge:** no open room, overlap, uneven floor or moved stamped panel.
- **60 ordinary sloped-roof buildings:** 58 solved, before and after. The other two (a gable over each room of one column, `ordinary` seeds 38 and 44) give no rooms in both: "lost its original polygon". That check is in `RecoverPolygonalSkins.cs`, outside this PR.
- **Rotated podium rounded to 0.1 mm:** now solved and merged. **Rounded to 1 mm:** still refused, now with a message about its uneven levels. Keeping every piece gave this model uneven floors.

The 39 models still without rooms: 20 unexpected adjacency, 12 "lost its original polygon", 7 changed room count. These have other causes.

## Tests

Local, Release, on the tested content:

| Suite | Result |
| --- | --- |
| Unit | 2537 passed, 0 failed (5 new) |
| Grasshopper | 71 passed, 0 failed |
| Native integration | 1027 run in 12 parallel shards: 1006 passed, 14 failed, 7 not run. `Compare-NativeBaseline.ps1`: matches the baseline, exit 0 |

The 14 failures and 7 not-run tests are the 21 known baseline entries. Eight failures have a different message from the stored one. All 11 managed failures were run on the old code too and give the same messages there. The 4 new native tests are in the inventory. The stamp test fails when the height tracking of point 5 is switched off (ceiling at 13.06 instead of 13.00).

Reproduce (redirect `APPDATA` while building, so nothing is installed):

```powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release --no-build
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release --no-build
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --no-build --logger "trx;LogFileName=native.trx" --results-directory TestResults
.\tools\ci\Compare-NativeBaseline.ps1 -Trx TestResults\native.trx -Baseline Testing\SAM.OCCT.IntegrationTests\native-test-baseline.json -Inventory Testing\SAM.OCCT.IntegrationTests\native-test-inventory.txt -RequireIssue
```

The random models come from a machine-local program (`SAM-BIM/review121/round2/generic`, modes `random2`, `named`, `ordinary`, `real`). It is not committed.

## Limits

- Alignment can move a corner by up to 2 mm, including a panel stamped to stay at its drawn height. It runs only when a build fails or leaves a piece under 1 mm wide.
- A step under 1 mm that no single plane can close, such as a roof just under a ceiling, stays as a thin wall piece. Thin wall strips above 0.001 m² are also kept, as before.
- Models that need it take up to two more native builds.
- The result of an aligned model can depend slightly on panel ids, because the generator gives new ids to every run and a few newly solved models then switch between two results that both pass.
- The outline route (rooms drawn with touching edges) finds its rooms in `RecoverPolygonalSkins.cs`, which this PR leaves alone. Small pieces dropped there were not examined.
- In Rhino only the two Towers were run, at 0 and 0.37 m.

## Next step

Hosted checks and review of the draft PR, then the owner's merge decision. The separate fix for wall types on tilted outline models follows.
