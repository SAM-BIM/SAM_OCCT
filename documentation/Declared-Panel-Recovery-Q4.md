# PR #105 · Recover declared boundaries and closed room skins

[Draft PR #105](https://github.com/SAM-BIM/SAM_OCCT/pull/105) targets `sow/2026-Q4` at
`57b5c6939db9886b4c8bb562b93387ca095b37dd`. Tested implementation
`68b4aa536500c1ff56d8aa58e277ba1e776bfc68`. See the PR for the final documentation
head and GitHub checks. Owner review and merge are pending.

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

## Unlabelled closed rooms

Set `_joinRoomSkins_` to true only when the input consists of separate closed rooms
and the small gaps between matching skins represent solid partitions or slabs.
For deliberate movement joints, voids and neighbouring buildings, separate the
input lists before joining. Identical clearances can express different design intent.
The API is `Create.RecoverRoomSkins(panels, out diagnostics, maxWallGap, maxSlabGap)`.
Grasshopper uses the defaults of 0.50 m for walls and 0.15 m for slabs. No per-panel
Bucket, Weight, MaxExtend, layer thickness or SurfacePosition is required.
Explicit SurfacePosition declarations cause refusal in this mode.

### SolverProperties and Solve3D

For closed rooms connect FromFile → SolverProperties (optional) → SAMOCCT.Solve3D.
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

- Require distinct polygonal skins without openings. Extract closed OCCT cells
  and account for each cell face against a separate source panel. Report excluded
  unattached roof panels, including their IDs at standard detail. Other unassigned
  inputs cause refusal. Inspect the exclusions before accepting the model.
- Require six quadrilateral sides per room near a common orthogonal building frame.
  Infer the frame from repeated wall and cap normals. Match opposing sides by
  clearance and projected span overlap above 55% of the smaller span on each
  transverse axis. This is a geometric heuristic for box-like rooms.
- Skip links across an intervening matched room. For equal priority limit normal
  displacement at original corners to half the gap limit. For unequal priorities
  permit up to the full limit. The tightest joined pair bounds each side.
  Rebuild corners by intersecting
  three planes, preserving unmatched planes. Check closure, unique room seeds,
  room count and the set of neighbour pairs with wall or slab orientation.
- Classify walls and caps in the building frame using ownership. Treat external
  downward faces as exposed. Check ground contact separately. The output uses
  new spaces and default constructions when available. Assign internal conditions.

## Declared input (default)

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

### SolverProperties validation at 68b4aa5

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
