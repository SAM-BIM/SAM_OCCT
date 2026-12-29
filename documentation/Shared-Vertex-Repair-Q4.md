# Shared vertices in Standard room recovery

[Draft #108](https://github.com/SAM-BIM/SAM_OCCT/pull/108), sow/2026-Q4. Follow-up to [room alignment](Room-Alignment-Q4.md). Tested code 64bdda177e452bd5327356e463280035ceed1a18. The two features are independent. This retry runs automatically on a failed closure check for Standard, including Auto routed to Standard. It does not impose a common elevation.

## What changes

The native decoder returns matching XYZ loops. Fitting each warped loop to its own Polygon3D plane can move a shared corner differently for each incident face. In 60 cell instances the native loops had zero free edges, but 15 decoded shells had free edges at 1 µm. Face3D creation added negligible movement. The previous projection and handoff investigation is local in .levels108/face-trace/FINDINGS.md.

OcctCellComplexBuilder retains the original point lists for simple loops in memory. OcctCellFace and ResolvedCellFace carry them through projection, without changing JSON or the native ABI. Shared face owners must agree on the exact ring up to rotation and reversal. Deserialized complexes lack this evidence. Retaining points costs memory during native solves.

SharedVertexRepair uses one variable per exact native XYZ, never a proximity weld. Each cell edge must occur twice. The solver removes each face's best affine height fit, then uses conjugate gradients to minimise the remaining planarity error jointly across incident faces. It iterates with updated tangential coordinates. This is a bounded numerical fit. ABI v5 loop points do not supply individual OCCT vertex tolerances or original surface equations. No claim is made that the fit recovers the original design planes.

RepairRoomVertices works on a deep copy, requires a unique panel match and keeps existing IDs and owner sets. It recalculates volumes and floor areas. The original candidate remains subject to rejection on any repair failure. No global tolerance, native build, Grasshopper port, gap trial, room count, containment or reverse-order check was relaxed.

Local retry limits chosen for review are 0.5 mm maximum corner movement, tighter explicit source MaxExtend, 0.5% face area change, normal dot product at least 0.99998 and 0.01% room volume change relative to the native volume. Each repaired shell must pass SAM closure, zero free and non-manifold edge counts, and OCCT validation including self-intersection checking. The retry excludes cases above the 500-input reverse limit, incomplete rings, internal loops, apertures, ambiguous mappings and large fits (over 256 corners per face or 16,000 across unique faces). Individual shell validation cannot establish intended partitions or prove every pair of rooms disjoint.

## Model checks

The table describes intermediate candidates before the mandatory reverse comparison. The count of open shells fell to zero in all four trials. All 60 repaired shell instances were closed at the original 1 µm threshold.

| Input | Order | Open before → after | Cells | Shared walls | Max move mm | Max volume change |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Face3D-home | Forward | 4 → 0 | 20 | 33 | 0.016787 | 0.00107% |
| Face3D-home | Reverse | 3 → 0 | 20 | 33 | 0.011812 | 0.00110% |
| Nine-space copies | Forward | 4 → 0 | 10 | 13 | 0.42103 | 0.00286% |
| Nine-space copies | Reverse | 4 → 0 | 10 | 12 | 0.24945 | 0.00180% |

**Historical result at 64bdda1.** At that revision Home still had different sorted room volumes between orders. The nine-space source has two repeated IDs for geometrically distinct walls. Production still refuses them. Reproduction re-keys only two copies and keeps every face. The resulting 10 candidates contain eight of nine expected points in separate rooms and two rooms without expected points in both orders. East1 remains missing. That is a separate partitioning investigation. No deletion, automatic ID replacement or expected-count override was introduced.

## Reproduce

Follow the [Release commands](Room-Alignment-Q4.md#evidence) with a fresh process APPDATA, staged SAM and SAM_Solver and the ABI v5 runtime. Append `|FullyQualifiedName~SharedVertex` to the integration filter. SharedVertexIntegrationTests uses the repository fixtures, exercises both orders and checks that public Standard still withholds order-sensitive results. SharedVertexTests covers the warped box, missing native evidence, ring comparison, excessive movement and a real gap.

Machine-local replay in SAM-BIM/.levels108/shared/live/replay.ps1 uses the V7 inputs, Auto in both orders and a separate direct Standard call for per-cell checks. It builds against the integration output and requires the original scratch paths. Results are in live/replay.log. Keep the two duplicate-ID substitutions confined to the reproduction.

Release at 64bdda1 passed 1,724 unit, 68 Grasshopper and 77 focused integration tests with zero skips, including six new unit and six new integration cases. The full integration suite was not run. Build warnings included MSB3277 and CS7035.

No Tas export or simulation was run. See the follow-up below for the current result.

## Standard projection follow-up

Before publication, isolated Windows Release at 73f3492462cc77f86bfae417fd4305c8df5db863 passed 1,726 unit, 68 Grasshopper and 77 focused native cases (above filter), no skips. The table above records the earlier code only. Changing the first projection frame in the Home wall union had produced one versus two polygons with the same planar inputs. Standard now selects the largest frame with geometric tie breaks within the reverse limit and separately reverses the merged output during the reverse solve. Original source indices stay in caller order. Public Solve3D keeps its original path.

Home now passes Auto with 20 closed rooms, 33 shared walls and matching sorted volumes at the existing tolerance in authored, reverse, cyclic, GUID and two seeded orders. The re-keyed nine-space Standard result is still withheld. No claim of arbitrary permutation or motion invariance. Rebased onto eb55402 for the first full hosted native comparison.

## Independent review and correction

Tested code d9d6097e3bdd61348a345c50a9a39a2fe1a2f231 on Q4 eb55402. This section supersedes the earlier candidate results above. No GitHub conversation, review or inline findings were present at review time.

- The fitted points passed a 0.5 mm veto before the final polygon projection. The maximum now includes the reconstructed vertices measured from exact native coordinates, including when a source imposes a tighter MaxExtend. The shared fit still applies the tightest explicit reach across all inputs because post-split attribution is ambiguous. It cannot certify native per-vertex tolerances. The per-face loop data are managed references, absent from JSON and the ABI. All native decodes pay the retention cost until collection, even when repair is skipped. The 16,000-point bound limits fitting, not retained memory.
- A sorted list of volumes plus a total shared wall count can accept a moved partition or exchanged neighbours. Standard now pairs rooms by interior locations, requires unique correspondence and compares volumes at the existing tolerance and shared owner pairs including panel group and multiplicity. Tests cover a 2.5/3.5 m width swap and moving the sole shared wall from the first pair to the last. This does not prove identical surfaces. The existing reverse limit of 500 inputs still applies.
- The controlled 90° Home solve returned 11 rooms in both orders. The unchanged Solve3D control also fell from 20 rooms and 601.301 m³ to 11 and 292.329 m³. It reported 39 of 124 sources dropped. Cleaned top 7.483 m, resolved top 6.035 m. The revised Standard path rejects a managed result with dropped sources when resolved cells fail to span the cleaned faces along the solver up axis within the largest effective input bucket plus distance tolerance. This conservative screen may reject protruding geometry. It cannot detect all missing internal rooms, and a large bucket can mask a loss. Supply a known room count when available.
- On the re-keyed nine-space copies, the in-place forward and reverse solves already have 5 versus 6 level frames and 43 versus 46 cleaned faces. The 13 versus 12 shared walls arise downstream of different geometry. The projection change cannot repair that discrepancy. East1 remains unresolved. No production re-keying, ordering override or edits to #93 ranking and extension.

### Motion checks

Move fixture copies using RigidMotion.All. The test transforms the boundary plane while retaining local loops and verifies transformed vertices within 0.1 µm. A preliminary Panel.Transform replay lost a vertex on a nine-vertex Home loop and was discarded. Forward candidate counts before the new height check follow. These are diagnostic results, not accepted room counts.

| Standard candidate | In place | Translate | 10 km | 1° | 45° | 90° | 180° |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Home | 20 | 12 | 11 | 20 | 11 | 11 | 11 |
| Nine-space copies | 10 | 8 | 9 | 9 | 9 | 10 | 10 |

Neither model is motion invariant. At 1° Home had an open shell. The new guards withheld all six motions of both models locally (0/6 successful recoveries each). At 90° nine-space showed about 23 mm centre drift and 0.517 m³ volume drift. Equal counts alone do not suffice. The regression checks protect publication. Nine-space must stay withheld. Any published moved Home must pass the inverse centre, volume and adjacency comparison from #110. Refusal is a safe outcome and is not counted as geometric recovery.

### Validation

With the same isolated Release setup and filter as above, 1,729 unit, 68 Grasshopper and 81 focused integration tests passed with no skips. Direct Auto replay on ten local selector copies, gap closing off and on, retained 20 Home rooms with 33 shared walls, 44 on two-level tilted and 22 on both whole-level controls. Revit Home failed vertical coverage and nine-space refused duplicate IDs. Panels-8SpacesModel still produced nine rooms without an expected count. These results do not certify design intent. No fresh Rhino or Tas run.

The first [hosted native comparison](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/50086463666) at 7f9c606 passed with 662 passes, 45 known failures and 7 skips. Build and SPDX passed. The 26 new cases plus four further regressions are now in the inventory. No baseline entry changed. See [draft #108 checks](https://github.com/SAM-BIM/SAM_OCCT/pull/108/checks) and its description for the final head and full local comparison. Reproduce with the commands in [Native-Tests-CI-Q4.md](Native-Tests-CI-Q4.md).

Next step is owner review of the conservative publication changes after all checks pass. Keep #93 separate until after merge.
