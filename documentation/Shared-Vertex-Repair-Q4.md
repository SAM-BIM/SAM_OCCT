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

**Neither model is released for simulation.** Home still has different sorted room volumes between orders. The nine-space source has two repeated IDs for geometrically distinct walls. Production still refuses them. Reproduction re-keys only two copies and keeps every face. The resulting 10 candidates contain eight of nine expected points in separate rooms and two rooms without expected points in both orders. East1 remains missing. That is a separate partitioning investigation. No deletion, automatic ID replacement or expected-count override was introduced.

## Reproduce

Follow the [Release commands](Room-Alignment-Q4.md#evidence) with a fresh process APPDATA, staged SAM and SAM_Solver and the ABI v5 runtime. Append `|FullyQualifiedName~SharedVertex` to the integration filter. SharedVertexIntegrationTests uses the repository fixtures, exercises both orders and checks that public Standard still withholds order-sensitive results. SharedVertexTests covers the warped box, missing native evidence, ring comparison, excessive movement and a real gap.

Machine-local replay in SAM-BIM/.levels108/shared/live/replay.ps1 uses the V7 inputs, Auto in both orders and a separate direct Standard call for per-cell checks. It builds against the integration output and requires the original scratch paths. Results are in live/replay.log. Keep the two duplicate-ID substitutions confined to the reproduction.

Release at 64bdda1 passed 1,724 unit, 68 Grasshopper and 77 focused integration tests with zero skips, including six new unit and six new integration cases. The full integration suite was not run. Build warnings included MSB3277 and CS7035.

Next review the fit bounds and retained-memory cost independently. Investigate Home order sensitivity and East1 separately. No Tas export or simulation was run.

## Standard projection follow-up

Before publication, isolated Windows Release at 73f3492462cc77f86bfae417fd4305c8df5db863 passed 1,726 unit, 68 Grasshopper and 77 focused native cases (above filter), no skips. The table above records the earlier code only. Changing the first projection frame in the Home wall union had produced one versus two polygons with the same planar inputs. Standard now selects the largest frame with geometric tie breaks within the reverse limit and separately reverses the merged output during the reverse solve. Original source indices stay in caller order. Public Solve3D keeps its original path.

Home now passes Auto with 20 closed rooms, 33 shared walls and matching sorted volumes at the existing tolerance in authored, reverse, cyclic, GUID and two seeded orders. The re-keyed nine-space Standard result is still withheld. No claim of arbitrary permutation or motion invariance. Rebased onto eb55402 for the first full hosted native comparison.
