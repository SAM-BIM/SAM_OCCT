# PR #105 · Recover declared panel boundaries

[Draft PR #105](https://github.com/SAM-BIM/SAM_OCCT/pull/105) targets `sow/2026-Q4` at
`57b5c6939db9886b4c8bb562b93387ca095b37dd`. Tested implementation
`10e3207c12c7a01f0bfc280968ada90fcc327840`. See the PR for the final documentation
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
No existing component, Solve3D setting, native ABI, or serialized model contract changes.
No pre-cleaning, forced sewing or global connectivity requirement.

## Supported input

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

The flat and tilted tower inputs lack the required declarations. Both were refused.
Closed but isolated rooms in unlabelled exports are a separate unresolved problem.
The owner should review the declaration and refusal contract and test a labelled
export in Rhino 9 before considering wider use.
