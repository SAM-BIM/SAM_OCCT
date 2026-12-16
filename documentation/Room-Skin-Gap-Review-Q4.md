# Review local room-skin gaps

[Draft PR #106](https://github.com/SAM-BIM/SAM_OCCT/pull/106) into `sow/2026-Q4` at
`57b5c6939db9886b4c8bb562b93387ca095b37dd`. Tested code `aed479428332ad8c5d33e3327088265e40edb261`.
See the PR for the final documentation head and hosted checks. No deployment.

## Scope and use

`SAM_Solver` AutoTuneSolver evaluates level closure, room count and wall ends. OCCT AutoTune3D
tunes closure or sweeps Extend3D. A missing shared partition can leave two closed rooms.
This separate managed review works on original polygonal panels without a native solve.
It compiles on Q4 without #105. Applying its suggestions to the room-skin path requires
a build containing that feature. Ordinary Solve3D uses different settings.

Connect the same original panels to SAMOCCT.ReviewRoomSkinGaps and the room-skin solver.
Use one building per branch. Turn on Run, inspect First and Second at the same index
and check Review. Distances are in metres. Search defaults to 0.75. IncludeCovered also
shows larger gaps already in range under local stamps. TrialBuckets is deliberately text.
Never wire a whole list of suggestions into SolverProperties. Check for intervening rooms,
expansion joints, shafts, voids, setbacks and other neighbours. Only after confirming
design intent, test a local stamp on the chosen original panels, solve again and compare
room ownership, adjacencies, area and volume. A global stamp can overwrite local settings.

## Implementation and limits

- Added `RoomSkinGapReview.cs` in the analytical OCCT solver, `SAMOCCTReviewRoomSkinGaps.cs`
  in Grasshopper and the corresponding unit and component test files. No existing ports,
  solver code, stored models, binaries or native interfaces changed.
- A balanced 3D bounding-box tree screens neighbours. Exact planar intersections require
  over 55% of the smaller face. This approximates the polygonal pairing rule. Rectangular
  recovery can use different axis tests. Caps use absolute normal Z at least 0.5.
  Wall and slab defaults are 0.50 and 0.15 m. The larger positive stamp takes precedence.
- A trial rounds the separation up to the nearest millimetre. At least two coincident
  perimeter edges per panel must have adjoining polygons extending away from the gap.
  Conflicting or incomplete support yields a check-only note. This cannot prove ownership,
  rule out intervening geometry or guarantee a successful join. Split edges may miss support.
  There is no inferred design intent, automatic change or application of suggestions.
- Skips unsupported inputs such as openings and declared surfaces. Reports skipped count.
  Work limits per branch are 500 results, 500,000 neighbour pairs, a separate 500,000
  support visits and 20,000 polygon projections. A partial warning requires isolating a
  smaller region. Very dense or complex faces can still be expensive. Limits apply to
  the new scan only. No claim is made about overall solver performance.

## Validation

Build dependencies SAM and SAM_Solver first. Use isolated APPDATA and a staged ABI 5 bridge
for Grasshopper tests. Run from the repository root in PowerShell.

```powershell
$env:APPDATA = Join-Path $env:TEMP ('occt-gap-' + [Guid]::NewGuid())
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.GrasshopperTests -c Release -m:1 -p:SAM_OCCT_SKIP_NATIVE_BUILD=true
```

Local Release passed 1,627 unit and 45 Grasshopper tests, zero skips. Following a native
copy contention and a stale test host, the final Grasshopper run reused the built references
with BuildProjectReferences=false. No native algorithm changed or full native suite run.
The stacked-storey test deterministically checks 1,000 neighbours among 2,000 panels.
A separate synthetic grid of 20,000 rectangular panels returned 10,000 pairs in 3.94 s
on this machine with the output limit raised to 10,000. This excludes input generation,
Grasshopper preview and solving. It is not a production benchmark.

Machine-local evidence under the SAM-BIM parent, outside Git, must be copied separately.
`.gap-review/` contains the benchmark and comparison harnesses and logs.
`.gh9-home-check/SAM-Selector-105/20261215-212205/Tas-v3-GapReview/` contains the Rhino 9
definition copies, launchers and logs. They use the v2 isolated #105 runtime for recovery
and a separate assembly load context for the Q4 scan. No Tas runs.
The five examples yielded 3 / 3 / 2 / 31 / 31 rooms and no SAM Check errors.
Both towers reported two check-only gaps involving detached panels. The 0.53101 m wall
gap was already covered by two 0.60 m stamps. Lowering just those stamps to 0.50 m
gave 22 shared walls. The suggested 0.532 m restored 23 shared walls, 10 shared floors
and 31 rooms. The local replay matched all 574 non-diagnostic, non-stamp lines at 0.60 m.

Next step is independent review of the trial criteria and false positives on unfamiliar
models, followed by owner disposition. Keep #105 and this change separate.
