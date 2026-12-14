# Order-independent free-edge measure (SAM_OCCT #102)

Draft PR record for [SAM_OCCT #102](https://github.com/SAM-BIM/SAM_OCCT/issues/102). Branch
`fix/102-order-independent-free-edges` into `sow/2026-Q4`. The base is Q4 `c77a31b72b51849ccca1658962c55cd6c82e978e`: the
#101 closeout, after merge `5ca4b66f`. SAM, SAM_Solver, SAM_Deploy, the native bridge and its ABI are not changed.

## Status

Draft for owner review. The tested content SHA is `faf5ff264cc34acae50669eb4876c59288513cd1`. Later documentation-only commits update this record, and the
PR description names the final head. Hosted CI runs only the managed tests (#92). It must not be marked ready or merged
without the owner's decisions below.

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
  (`Query.Watertightness`, the BOP-glue managed gate) is order-free, but it differs from the native count in three
  ways:
  - It counts an edge as naked when an odd number of faces use it. That flags every three-face wall junction.
  - It rounds vertices to a grid anchored at the origin, so a rotation moves vertex pairs across cell boundaries.
  - It cannot pair a long edge with the shorter edges along it (T-junctions).

  The issue's attribution of the 0-to-39 figure to `OcctOpenShellAnalysis` is therefore not right: the varying figure is
  the native one.

Measured on the same published faces (rebuilt bridge, `SewingTolerance` 0.01, fuzzy 0.001). Each row covers 17
presentations: as published, reversed, three seeded shuffles, the minX/minY/minZ/area-descending sweeps, and each of T,
Tz, R45 and R90 applied to the faces in two orders. The ranges below are over those 17:

| Solve (rooms, non-Air faces) | Native `Validate` | Welded grid | Conforming (new) |
| --- | --- | --- | --- |
| Face3D-home as stored (20, 160) | 0–23 | 78–84 | **0** in all 17 |
| Face3D-home reversed (20, 161) | 0–22 | 52–66 | **0** |
| Face3D-home T (20, 160) | 0–35 | 78–86 | **0** |
| Face3D-home Tz (20, 160) | 0–24 | 78–84 | **0** |
| Face3D-home R45 (20, 160) | 0–30 | 82–84 | **0** |
| Face3D-home R90 (20, 160) | 2–27 | 78–86 | **0** |
| Revit-home-panels as stored (7, 55) | 0–15 | 4 | **0** |
| Revit-home-panels reversed (6, 51) | 0–16 | 0 | **0** |
| Revit-home-panels R45 (21, 178) | 2–32 | 24–50 | **22** |
| whole-level-towers as stored, reversed, R90 (32, 215) | 0 | 92 | **92** |

On towers, the conforming count is 92 in every presentation. The free edges are the 4 edges of each of 23 Roof faces
that the raw route retains (`RetainDropped`) and that bound no room. The native sew drops a face it cannot join into a
shell, so the native count does not see these faces. The 22 on Revit-home-panels R45 belong to that
solve's 21-room result, not to the measure.

## Change

- **`Query.ConformingFreeEdges` (new, public, managed).** It runs in three steps:
  1. It clusters every loop vertex with every vertex closer than `OcctBuildOptions.EffectiveSewingTolerance`, the
     distance the native validator sews at. The clusters are the connected components, so input order and placement do
     not affect them.
  2. It splits each loop edge at every cluster that lies on it within that tolerance, so T-junctions conform.
  3. It counts the faces that use each conforming sub-edge.

  A sub-edge used by exactly one face is free. One used by more than two faces is non-manifold, which is expected between
  adjacent rooms. Overloads return the counts, and optionally the free sub-edges in a canonical order. Implementation:
  `Native/OcctEdgeConformity.cs`, which reuses `OcctOpenShellAnalysis.GetLoops` (made `internal`).
- **`ClosureSignature3D.ConformingFreeEdgeCount` (new, additive).** A new 7-argument constructor sets it. The existing
  constructors leave it at -1 (not measured). The solver records it on the final published faces
  (`FinalizeAndValidate`) and on the raw-adopted faces, including retained faces, using the same options as the native
  count. Nothing reads it: `NakedEdgeCount`, `IsRegressionOf`, `ToString`, AutoTune, ParameterDiscovery, raw adoption,
  the consolidation and post-merge gates, the BOP-glue guards and every golden expectation are unchanged.

## Consumers of the free-edge counts

| Consumer | Measure read | What it needs | Effect of switching to conforming |
| --- | --- | --- | --- |
| `AutoTune3DSolver`: baseline, `IsAcceptableRound`/progress (`naked strictly drops`), escalation stop, final warnings | `Signature.NakedEdgeCount` (native) | A count of real gaps on the round's faces that is monotone under repair | Removes order noise from accept and stop decisions. Rounds could be accepted or rejected differently. Owner decision OD-A. |
| `ClosureSignature3D.IsRegressionOf` (adoption and re-sew gates) | native | The same | The same as AutoTune, plus `ToString` in diagnostics |
| `ParameterDiscoverySolver` trial ranking | native | Trials compared on the same faces | Ranking ties change |
| `Panel3DSnapSolver` raw adoption (`EvaluateRawAdoption`, `RejectedNakedEdges`) | native on the decoded faces (before retained faces are added) | A raw closure check | Would count the raw faces' real gaps the same way. Not proposed. |
| `AcceptConsolidationRebuild` (appended vs rebuilt) and `ResolveStage` post-merge `mergedNakedEdges` | native | A comparison of two face sets | Could change which rebuild or merge is kept. Not proposed. |
| `HealStage.ValidateWires` (before/after sew) | native plus its wires | Naked wires for gap fill | The wires stay native-only. Not proposed. |
| BOP glue guard (`OcctCellComplexBuilder.IsInputCleanForGlue`) | native first, else the managed welded grid (`IsCleanForGlue`) | Every edge shared before glue is enabled | Conforming would no longer flag three-face junctions, so multi-room glue would be allowed more often. This is a glue-safety change. Owner decision OD-C. |
| `Query.Watertightness` and the GH `CreateAdjacencyClusterByShells` mesh pre-check | managed welded grid (per shell) | The gaps of one closed shell | On a single shell, parity and "used once" agree. The grid and T-junction faults remain. Not changed. |
| Golden masters (`GoldenMasterIntegrationTests`: raw `<= 0`; managed exact 0/0/0/32/8 and 0.21 m 0/0/0/24/0), `DeterminismIntegrationTests`, the #99/#101 zero assertions | native | Reproducible pins | A switch would re-pin two-level-tilted (32, 24) and towers (8) |
| Validation records and solver diagnostics (`Adopted raw (L0): …`, "AutoTune3D: … naked edge(s)") | native | A human-readable figure | The new count is in the signature but not in `ToString`. Adding it to the text is part of OD-B. |

## Tests

- **Unit** (`ConformingFreeEdgesTests`, 11 cases):
  - closed box 0 free and 12 edges; open box 4 free rim edges;
  - a three-face wall junction is non-manifold, not free;
  - a T-junction conforms (the welded grid flags it);
  - a corner moved within the tolerance is joined; a 5 cm lifted wall leaves free edges;
  - closed and gappy two-room sets give the same counts across reversed order, 5 shuffles and 5 rigid motions (each in
    two orders), including an oblique-axis rotation;
  - null and empty input;
  - `ClosureSignature3D`: the old constructors give -1, and `IsRegressionOf` and `ToString` ignore the new count.
- **Native** (`ConformingFreeEdgesIntegrationTests`, 12 cases):
  - Face3D-home solved as stored, reversed, T, Tz, R45 and R90: 20 rooms, signature conforming count 0, and the same
    counts in the published order, reversed, 3 shuffles and T/Tz/R45/R90 in two orders;
  - the as-stored guarantee: 20 rooms, 160 faces, native 0 and conforming 0;
  - with the largest face removed, the gap is counted the same in every presentation;
  - Revit-home-panels (as stored, reversed) and towers (as stored, R90): the signature count equals the measured count,
    and it is the same in every presentation.

## Validation

All runs are local Release builds of `faf5ff264cc34acae50669eb4876c59288513cd1` (clean tree), against the saved SAM `4a43dc41` and SAM_Solver `fd63b467` references. APPDATA was redirected, so `%APPDATA%\SAM` was not touched. The module-audit hook confirmed the loaded native bridges:

- rebuilt, used for the full shards, focused-rebuilt and Grasshopper: `runtime/faf5ff2-rebuilt/SAM.Occt.Native.dll`, `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f`;
- exact (#99), used for focused-exact: `runtime/faf5ff2-exact/SAM.Occt.Native.dll`, `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d`.

Changed managed assemblies:

- `SAM.Geometry.OCCT.dll`: `4b72ed9ea101d89d3123d7c5c5a632ff860f50bda7ec1f9d4aa30580a79ab704`;
- `SAM.Geometry.OCCT.Solver.dll`: `5b996da99f6fa0ba77d2ff9ab3b114113e390124afc90d4e3a5db5a296c5ff11`;
- `SAM.Analytical.OCCT.Solver.dll`: `48ed80e445e828dc7a49e36931e75d819f55bc8a1e8d0a5eeeb74205a59c62c5`.

The baseline for "same" below is the #101 tested run (`0ccce84`, the same tree as merge `5ca4b66f`), recorded in `.work-occt-95-20261214/results-0ccce84`. Two tests compare each result with that run: the outcome, and the error message.

- **Unit:** 1,519/1,519. The 1,508 existing cases are unchanged; 11 are new.
- **Grasshopper**, including the native-gated `CreateShells` cases: 43/43, all unchanged.
- **Focused native** (the #101 focus set plus `ConformingFreeEdges`, 262 cases): 254 passed and 8 failed on each bridge. The 250 existing identities are unchanged on each bridge, and all 8 failures are inherited. The 12 new cases pass.
- **Full native** (rebuilt bridge, five shards, 572 cases): 550 passed, 20 failed, 2 skipped. All 560 existing identities are unchanged. The 12 new cases pass. The 20 failures and the 2 skips (the unset large-panel fixture, and the native-missing test with native present) are those of #101. Against the saved Q4 baseline (`comparison-final.json`, hash checked), the differences are those recorded for #99–#101 plus the new cases.
- **Independent geometry audit** (the review's `audit/Program.cs`, unchanged). On both bridges the JSONL output is byte-identical to the #101 run:
  - as-stored Face3D-home: 20 rooms, 160 non-Air faces, 0 Air, 0 measured free edges (the audit's own reversed-order native count is 6, the noise this PR addresses);
  - reversed: sewn rebuild 20/20;
  - Tz whole-level-tilted: 22/22;
  - R90 two-level-tilted: 44/44;
  - 0.21 m: 22/22 with coverage on and off.
- **#101 guarantees:** `CoplanarPostMergeAdjacency` (20 closed rooms with no Air in every position) and `Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom` (7 rooms, 158.222 m³) pass unchanged on both bridges.
- **Order and motion table:** see Cause. The probe solves each presentation, then measures the published non-Air faces in 17 presentations.
- **Runtime:**
  - One conforming measurement takes 0.2–1.4 ms typically (11 ms at most, first call), against 27–194 ms for the native `Validate` on the same faces. A solve records it once, on the raw or the final faces.
  - Benchmark1500: 2.32 s, against 2.53 s on #101.
  - Summed durations of the shared full-native cases: 1,182 s, against 1,142 s on #101 (+3.4%). The focused runs took +4%. The audit ran at the same time on this machine, so these are upper bounds, not paired timings.

Hosted CI runs only the managed tests (#92); the native evidence is local.

## Owner decisions

- **OD-A. Keep `NakedEdgeCount` (native) as the decision input, and add the conforming count beside it (this PR).**
  The alternative is to switch AutoTune, `IsRegressionOf` and ParameterDiscovery to `ConformingFreeEdgeCount`. That would
  remove order noise from those decisions, but it would change AutoTune paths and re-pin the managed goldens:
  two-level-tilted 32 and 24, towers 8. It also changes the meaning: loose faces that bound nothing (towers: 92) would
  count, where the native sew ignores them. Recommended: accept the additive measure now, and switch in a separate PR
  after a fixture sweep shows the AutoTune effect.
- **OD-B. Use the conforming count as the pass/fail free-edge figure in validation records and new tests,** and keep the
  native figure as a diagnostic only. Recommended. Optionally add it to the signature's `ToString` later; that changes
  diagnostic text.
- **OD-C. BOP glue guard unchanged.** The guard is native first, with the welded grid as a fallback. Conforming treats a
  three-face junction as closed, which would enable glue on more inputs. Recommended: leave it, because that is a
  glue-safety decision outside #102.
- **OD-D. Loose faces count as free.** Retained input faces that bound no room (towers: 23 roofs) contribute their
  edges. Options: accept (recommended, because the published faces really have those edges), or add a separate
  "edges of faces that share no edge" figure.
- **OD-E. The tolerance is `EffectiveSewingTolerance`, with transitive clustering.** A chain of vertices each closer
  than the tolerance collapses into one cluster. This is order-independent, but it can join points slightly further
  apart than the tolerance, much as sewing does. Accept.

## Reproduce

Machine-local harness: `SAM-BIM/.work-occt-102-20261214/`, copied from the #95 harness. It needs the independent review's
folder `SAM-BIM/.review-occt-q4-release-20261213` (saved SAM and SAM_Solver builds, resources, the module-audit hook,
the rebuilt bridge) and the exact bridge under `Documents/Codex/2026-12-09/...`. Copy both when changing computers.

```powershell
.\build.ps1 -Suites Unit,Integration,Grasshopper   # Release build of the worktree, logs/source.txt records HEAD
.\runfull.ps1 -Tag <sha>                           # unit, Grasshopper, focused on both bridges, five native shards
.\audit.ps1 -Tag <sha>                             # independent audit, both bridges
.\compare.ps1 -Tag <sha>                           # identities against the saved Q4 baseline and the review run
```

Order/motion probe: build `probe/Probe.csproj` with `-p:AuditRuntime=../runtime/<stage>`, copy `Probe.*` into the stage, then run
`./probe.sh <stage> <fixture> none,none+rev,T,Tz,R45,R90` (bash). `PROBE_FREE=1` lists the free sub-edges with the faces near
them.

Evidence (machine-local):

- `results-faf5ff2/`: TRX files, logs, module lists, the audit JSONL, `comparison.csv` (Q4 baseline) and
  `comparison-vs-0ccce84.csv` (the #101 run);
- `results/probe-dev1-*.txt`: the order and motion tables. The `dev1` stage is the tested code without the tests.

## Risks and next step

- **Decisions still read the order-dependent native count** (OD-A). AutoTune and the goldens keep their current noise
  until the owner decides to switch.
- **Different meaning on loose faces** (OD-D). The conforming count includes faces that bound nothing, so it can be
  higher than the native count on raw-adopted results with retained faces (towers: 92 against 0).
- **Transitive clustering** (OD-E). Dense vertex chains closer than the tolerance merge into one cluster. No fixture
  showed this. The unit tests cover joins within the tolerance and gaps beyond it.
- **Coincident duplicate faces** still pair with each other and can hide a gap behind them. The native count behaves
  the same way.
- **No public signature is changed:** one new query, one new property and one new constructor overload. Golden
  expectations, tolerances, the ABI and Grasshopper parameters are untouched.

Next step: the owner reviews OD-A to OD-E. On acceptance, the PR can be marked ready after the hosted checks pass on the
final head. Merging needs separate owner approval, and the `PROJECT_PROGRESS.md` closeout follows the merge. The AutoTune
switch (OD-A) would be a follow-up PR with a fixture sweep. Recommended session: Opus, high effort, new session, Build
mode, because it changes decisions and re-pins goldens.
