# Review local room-skin gaps

[Draft PR #106](https://github.com/SAM-BIM/SAM_OCCT/pull/106) into `sow/2026-Q4` at
`57b5c6939db9886b4c8bb562b93387ca095b37dd`. Tested code `05a21dc8325ed96afaecffaa553e239c06f1b19c`.
See the PR for the final documentation head and hosted checks. No deployment.

## Scope and use

`SAM_Solver` AutoTuneSolver evaluates level closure, room count and wall ends. OCCT AutoTune3D
tunes closure or sweeps Extend3D. A missing shared partition can leave two closed rooms.
This separate managed review works on original polygonal panels without a native solve.
It compiles on Q4 without #105. Applying its suggestions to the room-skin path requires
a build containing that feature. Ordinary Solve3D uses different settings.

Connect original panels to SAMOCCT.ReviewRoomSkinGaps 1.0.2 and its Panels output directly
to Solve3D with room-skin joining enabled. One building per branch. No feedback loop.
Run enables the scan. Both Run and ApplyApproved default to false. With either off,
the Panels output passes through the original inputs. The Review and Gaps
outputs always describe the source panels. IncludeCovered also shows gaps above the
default limit already within local stamps. Search distance defaults to 0.75 m.

See the [component guide](ReviewRoomSkinGaps.md) for all ports and a worked example.
Use **Preview gap** on the component menu. Inspect the blue and orange outlines and
choose **Approve gap** only for a confirmed partition. Enable Apply approved to pass
stamped copies to Solve3D. Review always shows the original gaps. Switch off to revert.
The menu can remove one decision or clear all. Older v4 key ports remain voluntary
for serialized definitions. New placements do not require or display them.

Saved approvals bind both source GUIDs, ordered vertices, types, existing bucket
values and trial. Input list reorder is safe. Changes to a surface can require renewed
approval. Unmatched approvals are ignored. No match, unsupported inputs or partial
scans yield no stamps. Shared requests or overlapping third parallel faces within
the proposed band block the selected batch. No automatic inference of design intent
or rollback on a downstream solve failure. Verify ownership and room geometry.

## Implementation and limits

- Added `RoomSkinGapReview.cs` in the analytical OCCT solver, `SAMOCCTReviewRoomSkinGaps.cs`
  in Grasshopper and the corresponding unit and component test files. The optional apply controls and outputs append to the existing ports.
  No existing solver algorithm, stored models, binaries or native interfaces changed.
- A balanced 3D bounding-box tree screens neighbours. Exact planar intersections require
  over 55% of the smaller face. This approximates the polygonal pairing rule. Rectangular
  recovery can use different axis tests. Caps use absolute normal Z at least 0.5.
  Wall and slab defaults are 0.50 and 0.15 m. The larger positive stamp takes precedence.
- A trial rounds the separation up to the nearest millimetre. At least two coincident
  perimeter edges per panel must have adjoining polygons extending away from the gap.
  Conflicting or incomplete support yields a check-only note. This cannot prove ownership,
  rule out intervening geometry or guarantee a successful join. Split edges may miss support.
  No automatic approval or source file edits.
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

Local Release passed 1,630 unit tests at 1658ce2 and 49 Grasshopper tests at 05a21dc, zero skips. The managed scanner is unchanged. Following a native
copy contention and a stale test host, the final Grasshopper run reused the built references
with BuildProjectReferences=false. No native algorithm changed or full native suite run.
The stacked-storey test deterministically checks 1,000 neighbours among 2,000 panels.
At earlier scan-only head aed4794, a separate synthetic grid of 20,000 rectangular panels returned 10,000 pairs in 3.94 s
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

The v4 live test used the sibling Tas-v4-LocalBuckets folder and the same v2 recovery
runtime. Trials.py loads the review DLLs separately and feeds Panels into Solve3D.
Run Open v4 in Rhino 9.cmd, then compare Apply approved off/on/off on cases 5 and 6.
The demo preloads only the two previously validated tower keys. Both cases changed
22 to 23 to 22 shared walls, keeping 31 rooms and 10 shared floors. All seven other
cases retained their counts. No SAM Check errors in 18 toggle states. See local
trials-verify-20261216-150353.txt. No Tas runs or source edits. Managed tests include
an unapproved identical neighbouring gap, changed stamps, rejected partial inputs,
overlapping third faces, key and toggle gating, copy identity and preserved weights.

## Further testing on 16 December

The v5 folder Tas-v5-Review uses the same isolated solver with the new review assembly.
In Rhino 9, trials-verify-20261216-152449.txt records menu selection and approval, a
disabled check-only item, removal, clear-all and a GH component serialization round trip.
Approval on Model 5 did not activate on Model 6. Both changed from 22 to 23 shared walls
only with a matching approval and Apply enabled. The saved definition has five visible
inputs and seven outputs. No approvals are preloaded. V5 changes the interface only.

The local v4 assessment is in .gap-review/real/REPORT.md with source hashes, replay
programs and output logs. It covers 25 additional inputs, including intermediate and
reordered variants, plus a tower control. All 26 exported panel lists matched their
source order and serialized panel data. A temporary Rhino 9 run covered 17 join-mode
baselines, five local trial attempts and seven ordinary Solve3D comparisons.
The mixed set included already shared boundaries and inputs outside room-skin scope.
Only two of the additional inputs returned clusters in join mode, one retaining a
known cavity. Twelve failures involved insufficient edge support. Two 0.187 m trials
applied stamps without resolving the downstream failure. A successful application
does not certify room recovery. No private inputs or harness binaries are committed.

Existing direct adjacency creation on the six prepared Softhouse variants matched
the saved sorted volumes at 0.001 cubic metre precision, with one ambiguous location
per run. On one raw extraction ordinary Solve3D reported success with zero cells.
The 39-panel Revit Home ordinary solve with direct complex handoff produced seven
closed spaces in stored order and six in reverse at identical total volume to three
decimal places. These are separate solver investigations, not fixes in this PR.

Next independently review the menu, compatibility and neighbour guards. Investigate
Revit Home order dependence, workflow selection and explicit room validation separately.
Keep #105 and this change separate.
