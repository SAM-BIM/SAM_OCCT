# Order-independent free-edge measure (SAM_OCCT #102)

PR record for [SAM_OCCT #102](https://github.com/SAM-BIM/SAM_OCCT/issues/102) ([PR #103](https://github.com/SAM-BIM/SAM_OCCT/pull/103)).
Branch `fix/102-order-independent-free-edges` into `sow/2026-Q4`. The base is Q4 `c77a31b72b51849ccca1658962c55cd6c82e978e`: the
#101 closeout, after merge `5ca4b66f`. SAM, SAM_Solver, SAM_Deploy, the native bridge and its ABI are not changed.

## Status

Ready. All of OD-A to OD-E are accepted (OD-B on 14 December 2026). The owner approved the merge once the build passes.
The tested content SHA is `a4c415e7832ce44c1999f1c6dc03ac6e36ffabd4`. That commit fixes the two regressions the independent
probe reproduced against the first tested content, `faf5ff264cc34acae50669eb4876c59288513cd1`. Later documentation-only
commits update this record, and the PR description names the final head and its hosted checks. Hosted CI runs only the
managed tests (#92).

## Cause

There are two free-edge measures, and only one depends on order.

- **Native, order-dependent.** `Query.Validate(IEnumerable<Face3D>)` sews the flat face list with
  `BRepBuilderAPI_Sewing` (`ShapeSew.cpp`, `sew_and_heal`, manifold mode) and then counts `ShapeAnalysis_FreeBounds`
  edges (`ShapeValidate.cpp`). Manifold sewing pairs coincident edges two at a time. In a multi-room complex, the edges
  under and over every shared wall are used by three or four faces: floor A, floor B and the wall. Which copy is left
  unpaired, and how long edges are cut against shorter ones, depends on the order the faces are added. This count is
  the solver's `ClosureSignature3D.NakedEdgeCount` (`Panel3DSnapSolver.FinalizeAndValidate`, `ResolveStage.NakedEdgeCount`).
  The sew also keeps only faces it joins into a shell, so a face that bounds nothing is never counted.
- **Managed welded grid, order-free but wrong for room complexes.** `OcctOpenShellAnalysis.AnalyzeWatertightness`
  (`Query.Watertightness`, the BOP-glue managed fallback) is order-free, but it has three faults:
  - It counts an edge as naked when an odd number of faces use it. That flags every three-face wall junction.
  - It rounds vertices to a grid anchored at the origin, so a rotation moves vertex pairs across cell boundaries.
  - It cannot pair a long edge with the shorter edges along it (T-junctions).

  The issue's attribution of the 0-to-39 figure to `OcctOpenShellAnalysis` is therefore not right: the varying figure is
  the native one.

Measured on the same published faces (rebuilt bridge, `SewingTolerance` 0.01, fuzzy 0.001). Each row covers 17
presentations: as published, reversed, three seeded shuffles, the minX/minY/minZ/area-descending sweeps, and each of T,
Tz, R45 and R90 applied to the faces in two orders. The ranges are over those 17. The conforming column is identical at
`faf5ff2` and at `a4c415e`, and so are the edge and non-manifold totals, row by row:

| Solve (rooms, non-Air faces) | Native `Validate` | Welded grid | Conforming (edges, non-manifold) |
| --- | --- | --- | --- |
| Face3D-home as stored (20, 160) | 0–23 | 78–84 | **0** (195, 118) |
| Face3D-home reversed (20, 161) | 0–22 | 52–66 | **0** (198, 118) |
| Face3D-home T (20, 160) | 0–35 | 78–86 | **0** (195, 118) |
| Face3D-home Tz (20, 160) | 0–24 | 78–84 | **0** (195, 118) |
| Face3D-home R45 (20, 160) | 0–30 | 82–84 | **0** (195, 118) |
| Face3D-home R90 (20, 160) | 4–27 | 78–86 | **0** (195, 118) |
| Revit-home-panels as stored (7, 55) | 0–15 | 4 | **0** (83, 38) |
| Revit-home-panels reversed (6, 51) | 0–16 | 0 | **0** (80, 35) |
| Revit-home-panels R45 (21, 178) | 2–32 | 24–50 | **22** (219, 130) |
| whole-level-towers as stored, reversed, R90 (32, 215) | 0 | 92 | **92** (476, 0) |

On towers, the conforming count is 92 in every presentation. The free edges are the 4 edges of each of 23 Roof faces
that the raw route retains (`RetainDropped`) and that bound no room. The native sew drops a face it cannot join into a
shell, so the native count does not see these faces. The 22 on Revit-home-panels R45 belong to that solve's 21-room
result, not to the measure.

## Independent probe regressions (fixed at `a4c415e`)

The independent probe is `SAM-BIM/.work-occt-102-20261214/independent-review/Program.cs` (machine-local, unchanged). At a
10 mm sewing tolerance it measured:

| Probe presentation | `faf5ff2` (edges, free, non-manifold) | `a4c415e` |
| --- | --- | --- |
| Four faces, original | 12, 9, 1 | 13, 9, 1 |
| Four faces, face order reversed | 12, 9, 1 | 13, 9, 1 |
| Four faces, 180° rotation about X | 13, 10, 0 | 13, 9, 1 |
| Four faces, second loop reversed | 14, 12, 0 | 13, 9, 1 |
| One loose face, 5 mm wide | 1, **0**, 0 | 1, **1**, 0 |

1. **Ambiguous splits.** In the four-face probe, vertices `p` and `q` lie 7.5 mm either side of edge `a–b`, at the same
   position along it. Each is within 10 mm of the edge, but they are 15 mm from each other, so they are separate
   clusters that both split `a–b` at one place. `faf5ff2` ordered them by cluster id, which follows coordinate sort
   order, and split each loop edge in its own traversal direction. A 180° rotation swaps the order. A reversed loop
   splits the edge from the other end. Either way the faces on `a–b` produced different sub-edges (`a–p–q–b` against
   `a–q–p–b`) and stopped matching.

   Now each edge is split in a canonical direction, from the lower to the higher cluster id. Splits whose positions
   along the edge are within the tolerance of each other (chained) form one **ambiguous group**. Consecutive groups are
   joined completely: every member to every member of the next. No order is invented inside a group, and the groups
   depend only on the set of along-edge positions.

   In the probe, `a–b` becomes `a–p`, `a–q`, `p–b` and `q–b`, each used by both triangles on `a–b`. `a–p` is also used by
   the third face, so it is non-manifold. The other 9 triangle sides are free. That gives 13 edges, 9 free and 1
   non-manifold in every presentation.
2. **Repeated use by one face.** In the 5 mm loose face, the corners cluster in pairs, so both long sides and both
   1 m traversals collapse onto one segment. `faf5ff2` counted each loop edge, so the one face looked like two or more
   faces sharing an edge. Each face now counts once per conforming sub-edge across all its loops. The surviving segment
   is 1 free edge and 0 non-manifold.

**Fixture effect: none.** Across the 12 solves × 17 presentations above, the free, edge and non-manifold totals are
identical before and after the fix. None of these published face sets has an ambiguous split group, or a face that
uses one sub-edge twice. Evidence: `results/probe-dev1-*.txt` against `results/probe-dev3-*.txt`, summarised in
`results/sweep-dev1-vs-dev3.txt`.

## Change

- **`Query.ConformingFreeEdges` (new, public, managed).** It runs in three steps:
  1. It clusters every loop vertex with every vertex closer than `OcctBuildOptions.EffectiveSewingTolerance`, the
     distance the native validator sews at. The clusters are the connected components, so input order and placement do
     not affect them.
  2. It splits each loop edge, in canonical direction, at every cluster that lies on it within that tolerance, so
     T-junctions conform. Ambiguous split groups are joined without ordering, as described above.
  3. It counts the faces that use each conforming sub-edge, each face once.

  A sub-edge used by exactly one face is free. One used by more than two faces is non-manifold, which is expected between
  adjacent rooms. Overloads return the counts, and optionally the free sub-edges in a canonical order. Implementation:
  `Native/OcctEdgeConformity.cs`, which reuses `OcctOpenShellAnalysis.GetLoops` (made `internal`).
- **`ClosureSignature3D.ConformingFreeEdgeCount` (new, additive).** A new 7-argument constructor sets it. The existing
  constructors leave it at -1 (not measured). The solver records it on the final published faces
  (`FinalizeAndValidate`) and on the raw-adopted faces, including retained faces, using the same options as the native
  count. Nothing reads it: `NakedEdgeCount`, `IsRegressionOf`, `ToString`, AutoTune, ParameterDiscovery, raw adoption,
  the consolidation and post-merge gates, the BOP-glue guards, diagnostics and every golden expectation are unchanged.

## Consumers of the free-edge counts

| Consumer | Measure read | What it needs | Effect of switching to conforming |
| --- | --- | --- | --- |
| `AutoTune3DSolver`: baseline, `IsAcceptableRound`/progress (`naked strictly drops`), escalation stop, final warnings | `Signature.NakedEdgeCount` (native) | A count of real gaps on the round's faces that is monotone under repair | Removes order noise from accept and stop decisions. Rounds could be accepted or rejected differently. Not switched (OD-A). |
| `ClosureSignature3D.IsRegressionOf` (adoption and re-sew gates) | native | The same | The same as AutoTune, plus `ToString` in diagnostics |
| `ParameterDiscoverySolver` trial ranking | native | Trials compared on the same faces | Ranking ties change |
| `Panel3DSnapSolver` raw adoption (`EvaluateRawAdoption`, `RejectedNakedEdges`) | native on the decoded faces (before retained faces are added) | A raw closure check | Not proposed |
| `AcceptConsolidationRebuild` (appended vs rebuilt) and `ResolveStage` post-merge `mergedNakedEdges` | native | A comparison of two face sets | Could change which rebuild or merge is kept. Not proposed. |
| `HealStage.ValidateWires` (before/after sew) | native plus its wires | Naked wires for gap fill | The wires stay native-only. Not proposed. |
| BOP glue guard (`OcctCellComplexBuilder.IsInputCleanForGlue`) | native first, else the managed welded grid (`IsCleanForGlue`) | Every edge shared before glue is enabled | Conforming would no longer flag three-face junctions, so glue would be enabled on more inputs. Unchanged (OD-C). |
| `Query.Watertightness` and the GH `CreateAdjacencyClusterByShells` mesh pre-check | managed welded grid (per shell) | The gaps of one closed shell | Not changed |
| Golden masters (`GoldenMasterIntegrationTests`: raw `<= 0`; managed exact 0/0/0/32/8 and 0.21 m 0/0/0/24/0), `DeterminismIntegrationTests`, the #99/#101 zero assertions | native | Reproducible pins | A switch would re-pin two-level-tilted (32, 24) and towers (8). Unchanged. |
| Validation records and solver diagnostics (`Adopted raw (L0): …`, "AutoTune3D: … naked edge(s)") | native | A human-readable figure | The new count is in the signature, not in `ToString`. It is the pass/fail free-edge figure for records and new tests from now on (OD-B, accepted). |

## Tests

- **Unit** (`ConformingFreeEdgesTests`, 20 cases):
  - closed box 0 free and 12 edges; open box 4 free rim edges;
  - a three-face wall junction is non-manifold, not free;
  - a T-junction conforms (the welded grid flags it);
  - a corner moved within the tolerance is joined; a 5 cm lifted wall leaves free edges;
  - closed and gappy two-room sets give the same counts across reversed order, 5 shuffles and 5 rigid motions (each in
    two orders), including an oblique-axis rotation;
  - **new at `a4c415e`:** the independent four-face probe gives 13 edges, 9 free and 1 non-manifold in 7 presentations.
    These are: original; face order reversed; 180° rotation about X; second loop reversed; all three combined; an
    oblique rigid motion; and that motion shuffled with a reversed loop.
  - **new at `a4c415e`:** the 5 mm loose face is 1 free edge of length 1 m and 0 non-manifold. A duplicated face still
    counts as a second face, so the bottom rim becomes non-manifold, not free.
  - null and empty input;
  - `ClosureSignature3D`: the old constructors give -1, and `IsRegressionOf` and `ToString` ignore the new count.
- **Native** (`ConformingFreeEdgesIntegrationTests`, 12 cases, unchanged since `faf5ff2`):
  - Face3D-home solved as stored, reversed, T, Tz, R45 and R90: 20 rooms, signature conforming count 0, and the same
    counts in the published order, reversed, 3 shuffles and T/Tz/R45/R90 in two orders;
  - the as-stored guarantee: 20 rooms, 160 faces, native 0 and conforming 0;
  - with the largest face removed, the gap is counted the same in every presentation;
  - Revit-home-panels (as stored, reversed) and towers (as stored, R90): the signature count equals the measured count,
    and it is the same in every presentation.

## Validation at `a4c415e`

All runs are local Release builds of `a4c415e7832ce44c1999f1c6dc03ac6e36ffabd4` (clean tree; `logs/source.txt`), against the saved
SAM `4a43dc41` and SAM_Solver `fd63b467` references. APPDATA was redirected, so `%APPDATA%\SAM` was not touched. The
module-audit hook confirmed the loaded native bridges:

- rebuilt, used for the full shards, focused-rebuilt and Grasshopper: `runtime/a4c415e-rebuilt/SAM.Occt.Native.dll` (and
  `a4c415e-grasshopper`), `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f`;
- exact (#99), used for focused-exact: `runtime/a4c415e-exact/SAM.Occt.Native.dll`,
  `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d`.

Managed assemblies:

- `SAM.Geometry.OCCT.dll`: `eb976c4b2a6da46e1b3183e8fc193be8f179af3575fbae39fe9c090cff93241b`;
- `SAM.Geometry.OCCT.Solver.dll`: `9b4a8e6b9fd85153d27358a0de26c5d939243a9f7259b7a65415ee159a099e44`;
- `SAM.Analytical.OCCT.Solver.dll`: `24f73aa5e64972cbb8b9591082d24d7e770e84d8b3bf9d96b8af68e2e6a341ff`.

"Unchanged" below means the same test identity, outcome and error message. Two baselines are used: the #101 tested run
(`0ccce84`, the same tree as merge `5ca4b66f`, in `.work-occt-95-20261214/results-0ccce84`), and the `faf5ff2` run.

| Suite | Result | Against #101 (`0ccce84`) | Against `faf5ff2` |
| --- | --- | --- | --- |
| Unit | 1,528/1,528 | 1,508 unchanged, 20 new | 1,519 unchanged, 9 new |
| Grasshopper (incl. native-gated `CreateShells`) | 43/43 | 43 unchanged | 43 unchanged |
| Focused native, rebuilt bridge (262) | 254 passed, 8 failed | 250 unchanged, 12 new (pass) | 262 unchanged |
| Focused native, exact bridge (262) | 254 passed, 8 failed | 250 unchanged, 12 new (pass) | 262 unchanged |
| Full native, rebuilt, five shards (572) | 550 passed, 20 failed, 2 skipped | 560 unchanged, 12 new (pass) | 572 unchanged |

The 8 focused failures, the 20 full failures and the 2 skips are the inherited #101 set. The skips are the unset
large-panel fixture, and the native-missing test with native present. `compare.ps1` against the saved Q4 baseline
(`comparison-final.json`, hash checked) shows only the differences recorded for #99–#101 plus the new cases.

- **Independent geometry audit** (the review's `audit/Program.cs`, unchanged): all 8 JSONL outputs are byte-identical to
  the #101 run on both bridges.
  - As-stored Face3D-home: 20 rooms, 160 non-Air faces, 0 Air, 0 measured free edges. The audit's own native count in
    reversed order is 6, which is the noise this PR addresses.
  - Reversed sewn rebuild: 20/20.
  - Tz whole-level-tilted: 22/22.
  - R90 two-level-tilted: 44/44.
  - 0.21 m: 22/22 with coverage on and off.
- **#101 guarantees:** `CoplanarPostMergeAdjacency` (20 closed rooms with no Air in every position) and
  `Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom` (7 rooms, 158.222 m³) pass unchanged on both bridges.
- **Order and motion sweep:** the table under Cause is unchanged at `a4c415e`.
- **Runtime:**
  - One conforming measurement takes 0.3–1.4 ms typically, and 14 ms at most on a first call. The native `Validate` on
    the same faces takes 27–191 ms. A solve records the conforming count once.
  - Paired Benchmark1500, three alternating runs each: #101 averaged 3.05 s (2.93, 2.84, 3.37); `a4c415e` averaged 2.89 s
    (2.71, 3.16, 2.81).
  - Summed durations of the shared full-native cases: 1,149 s, against 1,142 s on #101 (+0.6%). The audit ran
    afterwards this time.

Hosted CI runs only the managed tests (#92); the native evidence is local.

## Owner decisions

All five are accepted. The owner's brief for #103 (14 December 2026), relayed verbatim by the #94 session, decided
OD-A, OD-C, OD-D and OD-E. The owner accepted OD-B the same day: "Accept OD-B, mark ready and merge once the build passes".

- **OD-A. Accepted.** The native `NakedEdgeCount` stays the decision input, and the conforming count sits beside it.
  AutoTune, `IsRegressionOf`, ParameterDiscovery and every native solver gate are unchanged, so no golden is re-pinned.
  A switch would be a separate PR with a fixture sweep.
- **OD-B. Accepted (14 December 2026).** The conforming count is the pass/fail free-edge figure in validation records
  and new tests. The native figure is kept as a diagnostic only. This PR does not rewrite any earlier record, and it
  changes no existing test or solver decision.
- **OD-C. Accepted.** The BOP glue guard is unchanged: native first, with the welded grid as the fallback.
- **OD-D. Accepted.** Loose retained faces that bound no room count: on towers, 23 roofs give 92 free edges.
- **OD-E. Accepted for this observational measure.** The tolerance is `EffectiveSewingTolerance`. Clustering is
  transitive, so a chain of vertices each closer than the tolerance collapses into one cluster. That cluster can span
  more than one sewing tolerance end to end. The ambiguous split groups chain in the same way along an edge.

## Reproduce

Machine-local harness: `SAM-BIM/.work-occt-102-20261214/`, copied from the #95 harness. It needs the independent review's
folder `SAM-BIM/.review-occt-q4-release-20261213` (saved SAM and SAM_Solver builds, resources, the module-audit hook,
the rebuilt bridge) and the exact bridge under `Documents/Codex/2026-12-09/...`. Copy both when changing computers.

```powershell
.\build.ps1 -Suites Unit,Integration,Grasshopper   # Release build of the worktree; logs/source.txt records HEAD
.\runfull.ps1 -Tag <sha>                           # unit, Grasshopper, focused on both bridges, five native shards
.\audit.ps1 -Tag <sha>                             # independent audit, both bridges
.\compare.ps1 -Tag <sha>                           # identities against the saved Q4 baseline and the review run
.\run.ps1 -Stage <sha>-rebuilt -Label bench-1 -Filter 'FullyQualifiedName~Benchmark1500'
```

- **Independent probe:** copy `independent-review/bin/Release/net10.0/*` into a new folder, overlay `runtime/<stage>-unit/SAM.*.dll`
  (without `SAM.OCCT.UnitTests.dll`), then run `dotnet FreeEdgeProbe.dll`. The overlay used is in
  `independent-review-run/`.
- **Order/motion probe:** build `probe/Probe.csproj` with `-p:AuditRuntime=../runtime/<stage>`, copy `Probe.*` into the
  stage, then run `./probe.sh <stage> <fixture> none,none+rev,T,Tz,R45,R90` (bash). `./sweepsum.sh <probe file>`
  summarises it. `PROBE_FREE=1` lists the free sub-edges with the faces near them.

Evidence (machine-local):

- `results-a4c415e/`: TRX files, logs, module lists, the audit JSONL, `comparison.csv` (Q4 baseline) and
  `comparison-vs-0ccce84-and-faf5ff2.csv`;
- `results-faf5ff2/`: the first tested content's run;
- `results/probe-dev3-*.txt` (the `a4c415e` code) against `results/probe-dev1-*.txt` (the `faf5ff2` code), summarised in
  `results/sweep-dev1-vs-dev3.txt`;
- `results/bench-*`: the paired Benchmark1500 runs.

## Remaining limits

- **Decisions still read the order-dependent native count** (OD-A). AutoTune and the goldens keep their current noise.
- **Different meaning on loose faces** (OD-D). The conforming count includes faces that bound nothing, so it can be
  higher than the native count on raw-adopted results with retained faces (towers: 92 against 0).
- **Transitive clustering and ambiguous groups** (OD-E). A dense vertex chain closer than the tolerance merges into one
  cluster that can span more than one tolerance. An ambiguous split group joins each member to both neighbours. That
  can give one sub-edge per member where a single ordered chain would exist, and it can mark the edge shared by the
  most faces as non-manifold (the four-face probe's `a–p`). No published fixture face set has either case.
- **Positions exactly at the tolerance.** A vertex-to-vertex, vertex-to-edge or along-edge distance that equals the
  tolerance to rounding can fall either side after a rigid motion. That limit is inherent in any tolerance test.
- **Per-face counting** means a face that really uses one sub-edge twice (a slit loop) counts it once, so the
  sub-edge reads as free. Distinct coincident faces still count separately, so a duplicate face can hide a gap. The
  native count behaves the same way.
- **No public signature is changed:** one new query, one new property and one new constructor overload. Golden
  expectations, tolerances, diagnostics, the ABI and Grasshopper parameters are untouched.

Next step: the main session marks the PR ready and merges it once the build passes on the final head (owner approval,
14 December 2026). The `PROJECT_PROGRESS.md` closeout, with the merge SHA, follows on `sow/2026-Q4`. A switch of the solver
decisions to the conforming count (OD-A alternative) would be a separate PR with a fixture sweep.
