# Rigid-motion invariance suite (SAM-BIM/SAM_OCCT#93, #92) - Q4 record

PR record for the geometry-trust invariance tests. Base `sow/2026-Q4`, stacked on the native CI PR (#109), whose
baseline mechanism makes each currently failing case a visible known failure instead of a skip.

## Status

Draft PR. Tests only; no product code changes.

## What is tested

A rigid motion must not change a model's rooms. For each case the input panels are moved, solved with
`Modify.Solve3D`, and the result is taken back through the exact inverse motion and compared with the solve in place:

- **room count** (cell count);
- **room-to-cell mapping**: a one-to-one match of cells by centre within 0.5 m (nearest pairs first, independent of
  cell order); an unmatched room is *lost* or *new*, and a matched centre must agree within 5 mm;
- **adjacency**: the set of matched room pairs that share a face (from the solver's resolved cell complex);
- **volume** of every matched room within 1 mm x the room's surface area (the volume a 1 mm boundary shift explains).

Motions (`RigidMotion.cs`): translate (123.4, -56.7, 7.8) m, translate far (10 000, 10 000, 0) m (a neutral offset,
no real-world coordinate), and rotations of 1, 45, 90 and 180 degrees about world Z through (1, -12, 0) m, which is
not the model centre, so a rotation also moves the model.

| Test | Cases |
| --- | --- |
| `MotionInvarianceIntegrationTests.Solve3D_RigidMotion_SameRoomsAfterInverseMotion` | 5 reference fixtures x {default route, forced managed route} x 6 motions = 60 |
| `NineSpaceWallCaptureIntegrationTests.AcceptanceChain_RigidMotion_SameSpatialResultAfterInverseMotion` | existing 6 (3 captures x translate, rotate 45) + 4 new at capture 0.55 (translate far, rotate 1, 90, 180) |
| `MotionInvarianceIntegrationTests.Solve3D_MachineLocalModel_SameRoomsAfterInverseMotion` | 5 motions on an optional model named by `SAM_OCCT_MOTION_PRIVATE_FIXTURE`; not run in CI (confidential models are never committed) |

Expectations come from the solve in place, so the suite checks invariance only, not whether the room count in place
is right. Cases that fail today are known failures in `native-test-baseline.json` (linked to #93); they are run, not
skipped, so a fix that makes one pass is reported as `UNEXPECTED_PASS` until its entry is removed in the same PR.

## Results at `sow/2026-Q4` 0090ff5

Local Release run (machine-local), SAM `4a43dc41`, SAM_Solver `fd63b46`, `SAM.Occt.Native.dll` sha256 `b40d3d28…`
built from the OCCT 8.0.0 SDK asset. Full integration suite: 688 tests, 636 passed, 45 failed, 7 not run (the 20
inherited failures of #109's baseline + 25 new invariance failures; 2 + 5 not run). Each cell: invariant cases of 6
(translate, translate far, rotate 1, 45, 90, 180).

| Fixture | Default route (raw-first) | Forced managed route | Worst managed case |
| --- | --- | --- | --- |
| tilted-two-spaces | **6/6** (2 rooms, raw adopted) | 3/6 | rotate 1/90/180: 2 → 1 room, shared boundary lost |
| whole-level-flat | **6/6** (22, raw) | 3/6 | translate, translate far, rotate 90: all 22 rooms change, largest by 16.4 m³ (level plane 4 cm lower) |
| whole-level-tilted | **6/6** (22, raw) | 3/6 | rotate 1 and 45: 22 → 19 rooms, 6 shared boundaries lost |
| two-level-tilted | **6/6** (44, raw) | 0/6 | translate: 29 → 30 rooms, 28 changed, up to 32.8 m³ |
| whole-level-towers | **6/6** (32, raw) | 0/6 | rotate 1: 24 → 31 rooms; translate far: one room changes 0.12 m³ |
| **Total** | **30/30** | **9/30** | |

Nine-space managed acceptance chain (`Clean3D(0.21)` → `Extend3D` → `AdjacencyCluster`): **0/10** invariant. Every
motion changes room bounds and volumes (for example East1 104.5 → 97.0 m³ and South1 69.5 → 77.1 m³ under a
translation: a partition moves 0.38 m). The cell count does not change in these 10 cases.

Reading:

- **The default route is invariant on all five fixtures under all six motions.** On the paper build (2026-11-23) the
  same route flipped raw adoption on 3 of the 5 fixtures under translation (the native sewing / free-edge measure,
  M2 in the BS2027 diagnostics). The face-preserving sewing and order-independent free-edge work merged since
  (#98, #100, #103) removed that on these fixtures.
- **The managed route (Clean3D / Extend3D) is not invariant**: 21 of 30 cases and all 10 nine-space cases change rooms,
  boundaries or volumes. This is #93's scope (equal-area and list-order tie-breaks, level-plane choice). The 2026-12-15
  attempt on `claude/93-ranking-midplane-exact-q4` showed that a position-free tie-break alone loses nine-space rooms in
  place, so the fix needs the owner's decision recorded there; these 31 known failures are its acceptance tests.
- The default route reaches the managed pipeline only when raw adoption fails, so the managed failures affect users
  on models that do not close raw, not on these five fixtures.

Every failing case is a baseline entry linked to SAM-BIM/SAM_OCCT#93 (group `managed`); the 5 machine-local cases are
`not-run`. Per-case lines: `INVARIANCE <fixture> | <route> | <motion> | rooms a -> b | lost/new/changed | max |dV| |
adjacencies | raw adopted` in each test's output.

## Validation

```powershell
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --no-build --blame-hang --blame-hang-timeout 30m --logger "trx;LogFileName=full-with-motion.trx" --results-directory results
.\tools\ci\New-NativeBaseline.ps1 -Reference results\full-with-motion.trx -Out Testing\SAM.OCCT.IntegrationTests\native-test-baseline.json -InventoryOut Testing\SAM.OCCT.IntegrationTests\native-test-inventory.txt -Configuration Release ...
.\tools\ci\Compare-NativeBaseline.ps1 -Trx results\full-with-motion.trx -Baseline Testing\SAM.OCCT.IntegrationTests\native-test-baseline.json -Inventory Testing\SAM.OCCT.IntegrationTests\native-test-inventory.txt -RequireIssue -DotnetExitCode 1
```

- Baseline: 52 entries (42 managed, 3 raw, 7 not run). The comparator matches the run (exit 0).
- Against #109's baseline the same run reports the 25 new failures and 5 not-run cases as drift, and the 30 added
  entries as `BASELINE_ADDED`. Once #109 is on the base branch this PR needs the owner's `native-baseline-approved`
  label for the added entries; until then the base has no baseline and that check is skipped.
- Run time: the 60 Table 2 cases take about 2 minutes in total; the nine-space cases a few seconds each.

## Next step

Owner reviews; the #93 fix (owner decision on the options in `Clean3D-Ranking-Midplane-Exact-Q4.md` of
`claude/93-ranking-midplane-exact-q4`) is measured by these tests.

Generated by Michal Dengusiak and CodeClaude
