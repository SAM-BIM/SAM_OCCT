# PR #105 · Recover declared boundaries and closed room skins

[PR #105](https://github.com/SAM-BIM/SAM_OCCT/pull/105) targets `sow/2026-Q4` at
`57b5c6939db9886b4c8bb562b93387ca095b37dd`. The latest tested content is
`6dacbc11ad065b771c7d9a018e01991418f39621` (review R1–R5, 2026-12-16). Earlier tested
content: recovery code `4eb7afeb10990f8b602d87c127cf90c5e01c4ad2` and the Solve3D version
`005c931875d32955d181ec9d32812394243f6637`. See the PR for the final documentation head and
GitHub checks.

## Status 2026-12-16 — review R1–R5 resolved

Independent architectural review of head `4b07754`: REVISE, with R1–R5 to resolve in this PR.
All five are implemented and tested at `6dacbc1`. Not merged, not deployed. No Tas or annual
simulation was run. Returned for independent review.

| Item | Resolution |
| --- | --- |
| R1 Ground | One convention for every recovery path: SAM `UpdatePanelTypes` at the z = 0 m datum, the same call the ordinary Solve3D and the outline/declared paths already get from `Analytical.OCCT.Create.AdjacencyCluster`. `FinishRooms` no longer overwrites it. It now gives unshared walls the generic `Wall` type, applies the convention, then assigns default constructions by the final type. A Summary Info line (`PanelRecoveryGround`) states the datum, the counts and the FloorExposed elevation range, and advises downstream `UpdatePanelTypes`/`SetPanelType` when nothing lies on the datum. A Warning flags unshared floors within 30 mm of the datum but outside SAM's 1 mm tolerance. |
| R2 Excluded panels | One Warning per excluded input panel (`PanelRecoveryExcluded`): GUID, type, area, inclination, top height and the recovered rooms directly above it (name, GUID, plan overlap, vertical gap, coverage). Overlap uses the inferred building up axis, nearest floor first, so a room is not credited with plan area already under a lower room. Overlaps under 1 % of the panel plan area are ignored. Coverage under 95 % is marked ambiguous. Exclusions are never reversed. The old per-panel Info lines and the "unattached roof" wording are replaced. |
| R3 Slivers | One Warning per recovered panel narrower than 20 mm and at least 10 times as long (`PanelRecoverySliver`). Width uses SAM `Geometry.Planar.Create.Rectangle2D` (minimum-area rectangle of the convex hull), and 2A/P for non-convex outlines. Panels are kept unchanged. |
| R4 Ignored inputs | With `_joinRoomSkins_` true, Solve3D adds one Warning (`SAM_OCCT_RECOVERY_IGNORED_INPUTS`, Summary). It names each standard-solve input that is connected or whose stored value differs from its declared default, and explains the SolverProperties stamps (BucketSize, Weight, MaxExtend) and their defaults. Untouched defaults, hidden inputs and the four inputs the branch reads are not listed. |
| R5 Coverage | 30 unit tests (`RecoveryReportTests`), 11 native integration tests (`RecoveryGroundAndReportIntegrationTests`) and 10 Grasshopper tests (`Solve3DJoinRoomSkinsTests`) run the real `SAMOCCTSolve3D.SolveInstance`. Grasshopper cases: input absent, false and true; refusal; Panels, AdjacencyCluster, Diagnostics and Successful outputs; R1–R4 messages and runtime Warnings. |

### Decisions and assumptions

- **Ground datum.** z = 0 m is SAM's existing convention, not a new rule. It does not assume that the lowest
  floor touches the ground. Raised split levels, elevated buildings and sloped floors keep FloorExposed, because
  `UpdatePanelTypes` tests `MaxElevation` within 1 mm. Geometry below the datum takes SAM's underground types.
  Ground contact at another level is a site decision for downstream preparation: use `UpdatePanelTypes` with
  `groundElevation_`, or `SetPanelType`, then `UpdateConstructionsByPanelType`. No datum input was added.
- **Bounds reuse existing ones.** The 30 mm near-datum band is the recovery residual edge-search bound. The
  20 mm sliver width is the recovery lateral support tolerance and the Solve3D `slitMinGap_` default. SAM
  `ThinnessRatio` was considered and rejected because it has no scale: it flags the legitimate 42 mm × 27 m tower
  strips as strongly as the 0.5 mm strips. In the five models the narrowest non-flagged panel is a 22.5 mm tower
  wall.
- **Excluded-panel frame.** Plan and height follow the inferred building up axis, so Tower and TowerTilted give
  identical associations. Inclination is reported instead of facing, because the stored winding of an excluded
  panel is checked by no room, and the two tower files store opposite windings.
- **R4 detection.** "Touched" means connected (`SourceCount > 0`) or a stored value different from the declared
  default. A wire that happens to carry the default value is still reported, because it is connected.
- **Codes and versions.** `PanelRecoveryGround`, `PanelRecoveryExcluded` and `PanelRecoverySliver` are appended
  as `DiagnosticCode` 31–33. Only the ground Info is raised to Summary. Solve3D stays `0.8.1`: the
  changes since the last release are additive (GH-H2), and no GUID, port order, access or default changed.
- **Unchanged.** Solver algorithms, matching and movement rules, native ABI, SAM core, deployment and the S-02
  input-level correction.

### Intentional differences

- **Classification.** A closed room on or below z = 0 m now gets SlabOnGrade or underground types with the
  matching default construction. Before, it got FloorExposed/WallExternal/Roof, unlike the outline path.
  None of the five validation models has a closed room at the datum, so their outputs do not change.
- **Diagnostics.** The 23 per-tower Info lines "Excluded unattached roof panel …" become Warnings with room
  associations. The room-skin summary wording changes. New ground Info, near-datum Warning and sliver Warnings
  were added. All of this is presentation only (DIAGNOSTICS_STANDARD 2.3).

### Validation of `6dacbc1` (local, Windows, redirected APPDATA)

The production `%APPDATA%\SAM` was not modified (`SAM.Analytical.OCCT.Solver.dll` still 2026-12-15 22:02).
Dependencies: SAM `4a43dc41` and SAM_Solver `fd63b46`, from the existing sibling `build/` folders.
Native bridge: the worktree's ignored `build/SAM.Occt.Native.dll` was pre-#94 (no ABI v5 sew export). It was
replaced with the current ABI v5 bridge from the main checkout (sha256 `4b8463a2916c2488…`). The build later
re-stamped the copy's two PE timestamp fields (6 bytes differ; sha256 then `5772bb9d917afac9…`), and the code is
otherwise byte-identical. The old file is kept in the evidence folder.

- Release build of `SAM_OCCT.sln`: 0 errors.
- Unit tests: 1,656 passed, 0 failed (1,626 before plus 30).
- Grasshopper tests: 58 passed, 0 failed, 0 skipped (48 before plus 10). Native ran.
- Recovery integration filter (`DeclaredPanelRecoveryTests|RecoveryGroundAndReportIntegrationTests`): 38 passed,
  0 skipped (27 before plus 11).
- Full native integration suite, same bridge, sequential runs:
  - `6dacbc1`: 611 tests, 589 passed, 20 failed, 2 skipped (34 m 33 s).
  - Baseline `4b07754`, built in a separate worktree from the same dependencies: 600 tests, 578 passed,
    20 failed, 2 skipped (34 m).
  - The 22 non-passing results are identical by test name and failure message (first 300 characters). The 11
    extra passes are the new tests. No new failure.
  - The 20 known failures are outside the recovery code:
    - `GoldenMasterIntegrationTests` ×7 (towers/tilted/flat goldens);
    - `NineSpaceWallCaptureIntegrationTests` rigid-motion ×6;
    - `Extend3DPlaneTargetIntegrationTests` ×4;
    - `CreateSpacesIntegrationTests` two-level-tilted (43 vs 44);
    - `WorkflowParityIntegrationTests` two-level-tilted;
    - `PR61Face3DHomeParityTests` (19 vs 20).
  - Skips: `LargePanelSewGuardIntegrationTests` (fixture not set) and the native-missing test (native present).
- Mutation checks, each reverted afterwards:
  - removing the ground convention fails 5 integration tests and 1 Grasshopper test;
  - removing the sliver report fails 1 integration and 1 Grasshopper test;
  - removing the exclusion report fails 9 unit, 2 integration and 1 Grasshopper test;
  - ignoring connected inputs fails 2 Grasshopper tests.
- **Five-model replay.** The replay calls `RecoverRoomSkins` exactly as the Solve3D join branch does, on base
  `4b07754` and on `6dacbc1`. Inputs are the three stripped generic models and both S-02-corrected towers, which
  carry 0.60 bucket stamps on the two facing walls.
  - Every non-diagnostic line is identical: rooms 3 / 3 / 2 / 31 / 31, 70/70 closed shells with interior
    locations, 481 panels with identical outline, type, construction and area.
  - Shared walls and floors 4/0, 2/0, 1/0, 23/10, 23/10, with identical adjacency pairs.
  - Volumes 374.4 / 74.7 / 93.6 / 9712.822 / 9712.822 m³; floor areas 96.0 / 24.9 / 32.0 / 3214.874 / 3214.874 m².
  - Ground: L-shape 3 SlabOnGrade (outline path, unchanged). Shaft, split levels and both towers report no panel
    on the datum. Tower FloorExposed spans z 12.24–27.45 m, TowerTilted 8.588–31.143 m.
  - Excluded: 23 per tower. Associations are identical in Tower and TowerTilted. 18 are clear. 5 are ambiguous
    (77–95 % coverage), because part of the panel lies under no recovered room, for example beside the removed
    S-02 cavity.
  - Slivers: exactly the two 0.51 mm × 27 m roof strips per tower (0.0138 m² each), the 1 mm strips found in the
    readiness review. No sliver in the three generic models. The 42 mm strips and the 22.5–26.7 mm walls are not
    flagged.
- Not run: live Rhino canvas and saved `.gh` reopen (no headless Rhino here). Tas, annual simulation, deployment.

Reproduce:

```powershell
$env:APPDATA = "<scratch folder>"   # keep production %APPDATA%\SAM untouched
dotnet build SAM_OCCT.sln -c Release
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter "FullyQualifiedName~DeclaredPanelRecoveryTests|FullyQualifiedName~RecoveryGroundAndReportIntegrationTests"
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release
```

Machine-local evidence (copy separately): `.gh9-home-check/SAM-Selector-105/review-r1-r5-20261216/`. It holds the
native-suite TRX files and non-passing lists for both SHAs (`native-suite/`), the
replay harness source, the baseline runtime, both replay outputs, a README with the replay command and the
replaced native bridge. Inputs are in `.gh9-home-check/SAM-Selector-105/inputs/`. The baseline was built in a
local detached worktree `SAM-BIM/SAM_OCCT-pr105-base-4b07754`, which is left in place and holds no unique work.

### Remaining limitations and risks

- Ground stays a z = 0 m convention. Towers on a podium (z ≈ 12.2 m) still need a downstream ground decision.
  The new Info line says so; recovery does not decide it.
- Excluded-panel associations are geometric evidence, not design intent. The 1 % and 95 % limits are
  reporting thresholds.
- The sliver test is 20 mm absolute. A legitimate panel narrower than 20 mm and more than 10 times as long would
  be warned (never changed). A non-convex strip wider than 20 mm with a narrow neck is not detected.
- Hosted CI runs unit tests only; native integration and Grasshopper native cases run locally.
- No live Rhino sign-off of the new Warnings or of reopening a saved definition.

### Next step

Independent review of `6dacbc1` and this record. After owner approval and green checks at the final head,
merge, then add the closeout to PROJECT_PROGRESS.md on `sow/2026-Q4`. Optional before Tas: replay the owner's v2
definition in Rhino 9 to see the new Warnings on the canvas.

## Status 2026-12-15

Ready for owner review. Not merged, not deployed by this PR. No annual Tas simulation.

- **Version.** Solve3D is `0.8.1`, not `0.10.0`. The new input is optional, defaults to false
  and is appended last, so GH_COMPONENT_STANDARDS GH-H2 requires a patch bump.
  Commit `005c931`.
- **Tower room count.** The 32 tower rooms reported below include strip S-02. It is a closed
  cell 0.111 m wide in the input (0.32 m after recovery, 5.93 m³, y ≈ −23.28 m). The owner ruled
  it a partition cavity on 2026-10-24, so the target is 31 rooms. The reference used for the
  "36 neighbour pairs" check also contains S-02. Recovery keeps every closed input cell, so a
  larger bucket alone cannot remove it; stamps of 0.60 and 1.00 on S-02, on its neighbours, or on
  both still gave 32 rooms.
- **Input-level correction** (no code change). Remove the six S-02 panels
  (`763f6aa3`, `5ec136d2`, `31f97c71`, `ae9d38d0`, `2f01b2fa`, `2a293c59`). The facing walls
  `5b9dbfd6` and `20fe83aa` are then 0.53 m apart, so stamp `BucketSize` 0.60 on them, or use
  0.60 on all panels.
  - Result in both towers: 31 rooms, 23 shared walls, 10 shared floors and one shared wall at
    y = −23.2716 m, matching the owner's ruling.
  - A global 0.50 stamp overwrites the 0.60 and leaves an external slot between those walls.
- **Downstream run.** One live Rhino 9 definition: the owner's v2, with the corrected tower inputs
  and bucket 0.60. The chain was Solve3D, CreateAnalyticalModelByAdjacencyCluster,
  CalculateFloorArea, MapInternalConditions, Check, then WorkflowTBD with Budapest weather,
  design days, IZAMs and sizing (annual simulation off).
  - All five models: WorkflowTBD `successful = True` and no SAM Check errors.
  - Rooms: 3 / 3 / 2 / 31 / 31.
- **Readiness findings** (read-only). These concern simulation preparation, not the recovery
  geometry.
  - The 23 excluded tower "roof" panels face down, 67–341 mm under the 22 lowest-storey rooms.
    They are evidence of an unmodelled podium or slab.
  - Tower lowest floors stay FloorExposed. Ground is an owner decision for downstream
    preparation, using `UpdatePanelTypes` / `SetPanelType`, then `UpdateConstructionsByPanelType`.
  - Tower outputs contain two roof panels 1 mm wide.
  - The three generic models match their references exactly in volume and area.
- **Open review findings.** (Superseded 2026-12-16: resolved in this PR, see the section above.)
  Proposed as follow-ups and not addressed in this PR; owner acceptance is required before merge:
  - R1: one ground convention across both recovery paths. `FinishRooms` overwrites
    `UpdatePanelTypes(0)`.
  - R2: report each excluded panel with the rooms above it.
  - R3: a warning for sliver panels.
  - R4: a warning when legacy Solve3D inputs are ignored in join mode.
  - R5: a Grasshopper test that runs the Solve3D join branch, plus managed unit tests.
- **Validation of `005c931`.** Local Release run with redirected APPDATA: 1,626 unit tests and
  48 Grasshopper tests passed. Native recovery tests were not rerun; the change is a version
  string only. Hosted CI runs unit tests and skips native tests.
- **Machine-local evidence.** Under the SAM-BIM parent folder `.gh9-home-check/SAM-Selector-105/`:
  `inputs/*-S02cavity-panel-input.sam`, `tas-readiness-20261215/` (report and analysis source)
  and `20261215-212205/Tas-v2/` (definition, launchers, TBDs, run log). Copy them separately.
- **Next step.** The owner reviews the PR and accepts R1–R5 as follow-ups or asks for them here.
  After approval and green checks at the final head, merge and add the closeout to
  PROJECT_PROGRESS.md on Q4.

## Use

In Grasshopper connect the original FromFile panel list to
`SAMOCCT.RecoverDeclaredPanels` → `AdjacencyCluster` → CreateAnalyticalModelByAdjacencyCluster.
Use one input list in metres. Set `_run` to true. A refusal returns no cluster and
`Successful = false`. Use the voluntary `diagnosticDetail_` input at 1 for proposed
panel movements. Review floor areas, ground datum, panel types and constructions before
using a result. A successful reconstruction does not establish design intent.

The corresponding library call is
`SAM.Analytical.OCCT.Solver.Create.RecoverDeclaredPanels(panels, out var diagnostics)`.
The standard solve, native ABI and model serialization remain unchanged.
No pre-cleaning, forced sewing or global connectivity requirement.

## Polygonal rooms without SurfacePosition

Set `_joinRoomSkins_` to true for closed polygonal rooms or supported outlines when
the small gaps between matching skins represent solid partitions or slabs.
For deliberate movement joints, voids and neighbouring buildings, separate the
input lists before joining. Identical clearances can express different design intent.
The API is `Create.RecoverRoomSkins(panels, out diagnostics, maxWallGap, maxSlabGap)`.
Grasshopper uses the defaults of 0.50 m for walls and 0.15 m for slabs. No per-panel
Bucket, Weight, MaxExtend, layer thickness or SurfacePosition is required.
Explicit SurfacePosition declarations cause refusal in this mode.

### SolverProperties and Solve3D

For polygonal recovery connect FromFile → SolverProperties (optional) → SAMOCCT.Solve3D.
Expose the voluntary `_joinRoomSkins_` input and `AdjacencyCluster` output. Set
`_joinRoomSkins_` and `_run` to true. Use one flat list in metres. Connect the
cluster directly to CreateAnalyticalModelByAdjacencyCluster. This branch runs before
the standard raw adoption check because closed but isolated rooms can pass that check.
The dedicated RecoverDeclaredPanels component uses the same implementation when
joining is enabled. Its default declared workflow continues to use the declarations.

In this mode only Panels, AdjacencyCluster, Diagnostics and Successful are populated.
Standard clean/extend settings, classification and CellComplex outputs apply to the
ordinary solve. The new input defaults to false. The Solve3D GUID and prior port
order are preserved. No new SAM_Solver parameter or model field is required.

| SolverProperties input | Effect on closed rooms |
| --- | --- |
| `bucketSizes_` | Largest positive stamp on either side sets the pair gap in metres, including slabs. Otherwise use 0.50 m for walls and 0.15 m for slabs. One value repeated for all panels overrides both defaults. |
| `weights_` | Equal priorities use the midplane. If any side in a group has a stamped weight, use the existing Solve3D weight resolver for the group. Highest priority determines the target offset. Tied leaders use the midpoint of their extreme offsets. Unstamped groups keep equal priority. |
| `maxExtensions_` | Each original panel limits the lateral growth of its own edges. Positive stamps override the 0.40 m default. Exceeding reach refuses the candidate and identifies the panel. Translation normal to the panel consumes no lateral reach. |

Use positive values for lengths. A zero stamp does not lock geometry. Supply
separate lists for intentional separations. Set diagnostic detail to 1 to inspect
the matched source IDs, offsets, priorities and reach refusals.

### Geometry checks

- Use distinct planar polygons with no holes or apertures. The ordinary solver
  remains available for other workflows. Joining is an explicit assumption.
- For closed rooms, match raw cell faces to source panels. Report unattached
  roofs, including IDs at standard detail. Check closure, unique room seeds,
  room count and the set of neighbour pairs with wall or slab orientation.
- For near-orthogonal six-sided rooms, retain the building frame inferred
  from repeated normals and require 55% projected span overlap in both axes.
- Other closed polyhedra use outward normals and projected polygon intersections.
  Require parallel sides with more than 55% of the smaller area overlapping.
  Reconstruct each moved vertex from its incident planes and check all extra
  constraints at ridges or apexes. Refuse incompatible moves or reversed edges.
  Shared facets with absolute vertical normal component at least 0.5 are
  treated as slabs. Review steep roofs, ground and tilted envelope types.
- If raw cells cannot account for the original outlines, try the finite-edge
  method. Match opposite complete polygon skins by projection within the
  configured range. Resolve the closest matches first, rejecting ambiguous
  ties. Require the selected plane to agree with adjoining outlines. Allow
  residual edge-supported shifts up to 30 mm. This branch does no lateral
  extension. Check a bijection between corrected boundaries and reconstructed
  panels, including ownership and room closure.
- The method cannot infer arbitrary design intent, repair every open shell,
  handle arbitrary topology changes or reproduce curved boundaries. Outward
  facing skin normals matter in the outline method. A refusal requires review.

## Declared input (RecoverDeclaredPanels default)

Each physical polygon must have a unique panel GUID and an unambiguous string
`SurfacePosition` in its SAM parameter sets. Use the existing source declarations.

| Declaration | Geometry convention |
| --- | --- |
| `AnalyticalBoundary`, `AnalyticalReferencePlane`, `AnalyticalPlane+Error` | One polygon per analytical region. Internal regions require two owners. |
| `RoomSideSurface` (optionally followed by a parenthesized note) | Two opposing WallInternal skins with outward normals pointing into the partition. Each moves half its construction thickness. Require matching positive layers, coincident full extents and exactly one opposite skin. |

The geometry path does not transfer design metadata, custom constructions or openings.
It refuses undeclared positions, holes, apertures, Air, Shade, Undefined and ambiguous
pairs. Do not assign a position just to make a model pass. A reflection that reverses
the intended outward convention must be corrected upstream using known source normals.

## Implementation and limits

- `SAM.Analytical.OCCT.Solver/Create/RecoverDeclaredPanels.cs` and the solver project
  reference to SAM.Architectural implement the opt-in path and layer checks.
  The two recovery codes are appended to `DiagnosticCode.cs`.
- Coincident paired skins vote once. Original edges of nonparallel neighbours support
  finite, overlapping perimeter segments. Residual plane search is 30 mm with 20 mm
  lateral allowance. Offsets are rounded to micrometres. Keep an existing supported
  plane. A nonzero correction needs a strict length majority and two independent
  directions. All targets use the same snapshot. These are exploratory bounds for
  alignment noise, not criteria for filling a physical gap.
- Build native cells and SAM topology, then require a one-to-one match of physical
  boundaries, expected owner counts, and closed spaces. Refuse partial results. The
  strict check can reject valid face splits. Correlated errors, overlapping input
  buildings and large models remain unqualified. The search compares panel pairs.
- `SAM.Analytical.OCCT.Solver/Create/RecoveryReport.cs` (2026-12-16) holds the shared finish step of every
  recovery path. It ensures interior locations, then reports ground and slivers. It also holds the SAM ground
  call used by `FinishRooms` and the excluded-panel association. `SAMOCCTSolve3D.IgnoredJoinInputs` holds the R4
  check. `RecoveryReportTests`, `RecoveryGroundAndReportIntegrationTests` and `Solve3DJoinRoomSkinsTests` cover
  them.
- `SAMOCCTRecoverDeclaredPanels.cs` is a new off-by-default component. The
  `DeclaredPanelRecoveryTests.cs` files in Unit, Integration and Grasshopper cover
  the managed refusals, geometry and component behaviour. Tests use synthetic inputs.

## Reproduce

Build SAM and SAM_Solver first with matching Q4 dependencies. Follow TESTING.md for
native runtime setup. Confirm that native cases execute instead of skipping.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter FullyQualifiedName~DeclaredPanelRecoveryTests
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release
```

### Polygonal recovery at 4eb7afe

One live Rhino 9 Grasshopper definition used a List Item controlled by an integer
slider, one FromFile, SolverProperties, Solve3D, model creation, CalculateFloorArea
and SAM Check. No Python component. The first three files were copies of the
Validated-Generic-Examples method inputs with only SurfacePosition parameters
removed (23, 18 and 13). The two original tower files were read directly.
No evaluator data was supplied to the solver. All five positions used bucket
0.50 m, weight 1.0 and extension 0.40 m. The final switch from 4 to 0 restored
the original L-shaped result.

| Slider | Model | Input panels | Spaces | Output panels | Shared walls | Shared floors |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 0 | L-shaped pitched roof | 23 | 3 | 19 | 4 | 0 |
| 1 | Narrow shaft | 18 | 3 | 16 | 2 | 0 |
| 2 | Split levels | 13 | 2 | 12 | 1 | 0 |
| 3 | Tower | 215 | 32 | 228 | 26 | 10 |
| 4 | TowerTilted | 215 | 32 | 228 | 26 | 10 |

The first three saved analytical models matched all 47 independent reference
panel outlines, panel types and room assignments at six decimals after
collinear point removal. Both towers matched their earlier successful baselines (32 rooms including the S-02 cavity; see Status 2026-12-15).
Each tower excluded 23 unassigned roof fragments. SAM Check reported zero
errors and one missing internal condition per space. Review ground datum,
materials, exposure, schedules and internal conditions before simulation.
Tas was not run. The slider, inputs and logs are local test artifacts.

The L-shaped room originally had its space location at the re-entrant corner
(4, 4, 2.1) m. Recovery now verifies strict containment and replaces boundary
locations while preserving the space ID and relations. The repeated live export
placed it at (3.3333, 3.3333, 2.1) m. Independent ray intersections confirmed
all 72 exported space locations inside their respective shells. Floor areas
for slider positions 0 through 4 were 96.0, 24.9, 32.0, 3214.874 and 3214.874 m².

Release validation passed 1,626 unit and 48 Grasshopper tests. All 27 focused
recovery tests passed on each of two native bridges. The new tests
include a closed concave room facing an oblique room beneath a sloping roof,
restricted lateral reach, a shaft and a step without declarations or layer
thickness. A replay of all five examples with and without SolverProperties
passed six presentations per model (60 positive solves). The three stripped
inputs matched reference room boundaries under each presentation. An
uncorrected reflection of the stripped inputs reversed the required normals
and was refused. Vertical translation changes ground exposure as noted below.
The full native comparison below predates these changes.

### Historical SolverProperties validation at 68b4aa5

Isolated Release runs passed 1,626 unit tests and 48 Grasshopper tests. All 21
focused recovery tests ran and passed on each ABI 5 bridge. Two additional
integration cases were added after the unit and Grasshopper runs with no change
to production code. Controls include opposite weight priorities, a one-sided
bucket, a slab outside the default gap, one long wall with two neighbours and
a floor whose lateral extension is restricted independently of the moving wall.

Both original towers were tested with and without stamps in six presentations
each. Stamps were 0.50 m bucket, 1.0 weight and 0.40 m extension on every panel.
After undoing the presentation transform and ignoring collinear points, the
228 panel boundaries, types and 32 sets of room boundaries matched each tower's
own baseline to six decimal places across all 24 runs. These are two poses of
one design. The three declared examples below matched their reference room
boundaries in 18 positive replays with stamps. They test the declaration path.
An uncorrected reflection was refused for each declared example. Raising the
L-shaped model without the ground changed three ground slabs to exposed floors.

A live Rhino 9 Grasshopper run passed all 215 unchanged TowerTilted input panels
through SolverProperties, Solve3D, analytical model creation, floor area and Check.
The diagnostics counted 215 stamps for each setting. All 36 reference neighbour
pairs matched, with 26 shared walls and 10 shared floors in one connected group.
The exported model matched the independent unstamped replay. Recovery reported
23 excluded roof panels. Check reported 32 missing internal conditions and zero
errors. This uses a local isolated build. No installer or simulation was run.
The wider native comparison below predates this integration.

### Historical closed-room validation at 88a1a1a

Release tests passed locally on Windows with 1,626 unit tests, 48 Grasshopper
tests and 14 focused recovery tests on each of the two ABI 5 bridges. Controls
cover a tilted narrow room, slab, step, detached roof, incomplete room, supplied
declarations and gaps exceeding configured limits. The full native comparison
below predates this mode.

Both original Tower and TowerTilted panel files yielded 32 spaces, 26 shared
walls and 10 shared floors in six presentations each (original, reversed,
shuffled, rotated about Z, translated and mirrored). These are counts.
An additional live Rhino 9 Grasshopper run used the isolated PR assemblies,
the unchanged TowerTilted-panel-input.sam and no Python component. Of 215
input panels, 23 unattached roofs were excluded. The 228 output panels
included 26 internal partitions and 10 internal floors with corresponding
default constructions. Matching exported rooms to original floor centres
gave one connected group and exactly the same 36 neighbour pairs as the
tilted reference. 24 shared faces labelled as floors in the reference became
walls. All shared types agreed with the storey separation of the two rooms.
SAM Check reported 32 missing internal conditions and no errors. The test
files and launcher are machine-local. No simulation or deployment was performed.

### Historical declared-only validation at 10e3207

Local Windows validation used isolated Release builds with staged SAM and SAM_Solver
dependencies, redirected APPDATA, and xUnit via dotnet vstest. No installation or engine run.

- 1,626 unit and 47 Grasshopper tests passed, including component SolveInstance with
  Grasshopper data access and captured output writes. No live Rhino UI sign-off.
- All eight focused integration-project cases passed on each ABI 5 bridge
  (`70a1759b` and `c993df64`). Controls include separate buildings 15 mm and 180 mm
  apart, an incomplete building, tied evidence, a 230 mm step, a narrow room and a
  pitched roof on a concave footprint.
- Wider native comparison runs the 573 existing integration cases on the base and
  the implementation before final disposal, diagnostic and test refinements. The
  focused runs above use the final code. See the PR description for the comparison
  outcome and any differences. The full native suite is separate from GitHub CI.

### Additional local examples

Machine-local files under SAM_daily/2026-10-24-OCCT-models and the SAM-BIM parent
`.gh9-home-check/PR/probe-{focused,exact}` are not in Git. Copy them separately
for a cross-machine replay. The API used only method inputs from
Validated-Generic-Examples-20261024. A separate comparison read the references after
reconstruction. The same 47 panel corner sets and room assignments matched in all
18 positive runs per bridge (original, reversed, shuffled, rotated, translated and
reflected with outward normals restored). Comparison removes collinear vertices and
rounds coordinates to six decimals after undoing motion. It does not certify winding
or material identity. Moving the geometry upward without moving the ground changed
three L-shape slabs to exposed floors. Each uncorrected reflection was refused.

| Example | Rooms | Panels | Shared faces |
| --- | ---: | ---: | ---: |
| Concave L with pitched roof | 3 | 19 | 4 |
| 300 mm shaft | 3 | 16 | 2 |
| 150 mm step | 2 | 12 | 1 |

Both unlabelled towers remain refused in default declared mode. Use the explicit
closed-room mode above only after reviewing the gap assumptions.
