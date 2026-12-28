# SolveRooms: panel types on tilted outline models (Q4)

## Status

Draft PR from `fix/outline-tilted-types-q4` into `sow/2026-Q4`, which already holds #121 and #122 (`fb1c64c`). Not merged: no merge approval yet. Tested content: `9a026f6`; record-only commits follow. The PR number, final head and hosted checks are in the PR description.

## Problem

A building drawn as room outlines and tilted by more than 5 degrees got shared walls typed `FloorInternal` and outside walls typed `FloorExposed` or `Roof`, with the matching constructions. `SAMAnalytical.Check` does not report it.

1. **All outline models.** `Analytical.OCCT.Create.AdjacencyCluster` reads wall, floor and roof from the world vertical with a 5 degree wall limit (`maxAngle`). The outline route took those types as they were.
2. **Roofs past vertical, found while reviewing the first version of this fix.** SAM's ground rule (`UpdatePanelTypes`) reads floors and roofs from the world normal. A pitched roof that a steep tilt turns past vertical became `FloorExposed`, or `UndergroundSlab` below z = 0. This also happened on closed-skin rooms, and on outline rooms after `bucketBetweenLevels_` merged levels.

## Change

All in `SAM.Analytical.OCCT.Solver`:

- `BuildBoundaries` (`RecoverDeclaredPanels.cs`) repeats the same 5 degree rule about the building's own vertical (`BuildingUp`, from the declared panel types), then the ground rule and the default constructions. It is skipped when that vertical is world Z. `RecoverDeclaredPanels` shares this code, so tilted declared-surface inputs are corrected too.
- `ApplyGroundConvention` (`RecoveryReport.cs`), used by every recovery route, shows SAM a cap that the tilt turned past vertical with its normal reversed, takes the resulting type and keeps the original geometry. No cap of an upright building qualifies.
- The level merge message about panel types (`LevelChecks.cs`, #121) said that panels "of the tilted building" had a wrong type. Outline models are now right before the merge, so the message is left only for very steep roofs (see Limits) and says that.

No new thresholds. No change to Clean3D, Extend3D, global tolerances, the native library, `Create.AdjacencyCluster` or SAM. The Grasshopper component and its version are unchanged.

## Results

Each tilted result was compared panel by panel with the upright model: type, construction, area, position and sharing. Expected ground types were worked out separately from SAM's rule and each panel's highest point.

| Check | Runs | First version | Now |
| --- | ---: | ---: | ---: |
| Three Generic models: 12 tilts from 0.5 to 85 degrees, 6 axes, bucket 0 and 0.21, at 100, 0, -2 and -50 m | 1,728 | 10 wrong | 0 wrong |
| Two rooms with a 0.15 m floor step and a roof of 0 to 86 degrees, as outlines and as closed skins: 5 tilts, 5 axes, bucket 0 and 0.21, four heights | 2,800 | 121 wrong | 0 wrong |

- **Bucket on tilted outline models.** Generic-SplitLevels merges its step at 0.21 with the same types, areas, movement and volume change as upright, and without the message about wrong types that Q4 gave (4 panels at 8.6 degrees). The other two Generic models have nothing to merge.
- **Same as Q4.** 32 runs on 16 models (both Towers at 0 and 0.37, 11 upright models and three synthetic ones at 0 and 0.21) give the same panels, types, constructions, areas, positions and messages. Only the wording of the steep-roof message changed afterwards.
- **Tower and TowerTilted:** 31 rooms, 23 shared walls and 10 slab pairs, with 11 lower levels at 0 and one at 0.37.
- **Rhino 9**, private Release build, not installed: SolveRooms > MapInternalConditions > CreateAnalyticalModelByAdjacencyCluster > Check on Generic-SplitLevels (upright and 20 degrees, bucket 0 and 0.21) and on the pitched L-shape (upright at 0, 20 degrees at 0 and 0.21). Rooms, types, constructions and areas agree between upright and tilted, apart from the pitched model's floors, which stand on z = 0 upright (`SlabOnGrade`) and rise above it when tilted (`FloorExposed`). Check gave 0 errors and warnings and 4 or 5 gas-layer messages. No unassigned spaces and no component errors.

## Tests

Local, Release, on the tested content, with SAM's resource files present so that constructions are not empty:

| Suite | Result |
| --- | --- |
| Unit | 2537 passed, 0 failed |
| Grasshopper | 71 passed, 0 failed |
| Native integration | 1131 run in parallel processes: 1110 passed, 14 failed, 7 not run. `Compare-NativeBaseline.ps1`: matches the baseline, exit 0 |

The 14 failures and 7 not-run tests are the 21 known baseline entries. Eight failures have a different message from the stored one, as before this change.

- `OutlinePanelTypeIntegrationTests` (83 cases): the three Generic models (fixtures in `Fixtures/RoomSkins`) at 2.9 to 85 degrees about three axes, pinned upright types, the `SolveAligned` path of the component with and without a bucket, and a roof past vertical above and below ground on both routes. The tilt comparison fails if constructions are empty.
- `DeclaredPanelRecoveryTests`: the tilted outline test now compares panel types; new test for tilted declared surfaces.
- `RoomLevelBucketIntegrationTests.SolveAligned_TiltedOutlines_MergesByRoleAlongTheAxis` (#121) expected the message about wrong types. It now expects none.
- 104 tests added to `native-test-inventory.txt`. The baseline is unchanged.

Reproduce (redirect `APPDATA` while building, so nothing is installed, and copy `SAM/files/resources` to `SAM\resources` in that folder):

```powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release --no-build
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release --no-build
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --no-build --logger "trx;LogFileName=native.trx" --results-directory TestResults
.\tools\ci\Compare-NativeBaseline.ps1 -Trx TestResults\native.trx -Baseline Testing\SAM.OCCT.IntegrationTests\native-test-baseline.json -Inventory Testing\SAM.OCCT.IntegrationTests\native-test-inventory.txt -RequireIssue
```

The comparison program and the Rhino scripts are machine-local and not committed.

## Limits

- Ground contact still follows SAM's rule at world z = 0, by the highest point of each panel. A tilted building is therefore rarely `SlabOnGrade`.
- The building's vertical comes from the declared panel types. If those types are wrong or walls are missing, world Z can be used as before.
- When a bucket merges levels, or the rooms are closed skins with sloped faces, a roof more than 60 degrees from level is typed as a wall, upright or tilted. Without a merge the outline route keeps it a roof up to 85 degrees. This is older behaviour, unchanged here, and Diagnostics report it on a merge.
- Models refused with "lost its original polygon" were not examined.

## Next step

Hosted checks and review of the draft PR, then the owner's merge decision. The BS2027 Tower results are rerun after the merge.
