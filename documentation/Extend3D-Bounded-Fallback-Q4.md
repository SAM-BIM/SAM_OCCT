# Extend3D fallback preserves walls and openings · SAM_OCCT#96

## Status

[SAM_OCCT#97](https://github.com/SAM-BIM/SAM_OCCT/pull/97) (branch `fix/96-extend3d-bounded-fallback`, open; full native suite recorded below, awaiting review and owner approval) targets Q4 base `44259018be620046cef524f7727a016818fa74f4`. Tested source and regression tests are at `0fb40ed82d560380d0b29816e28b405e268f3ec1`. SAM `4a43dc41e2bfb04493eb100b359eae4d1021ddba` includes the merged Face3D transform fix. SAM_Solver is `fd63b4670cd4baeb20a74312aacc17eb177ecc18`. [SAM_OCCT#96](https://github.com/SAM-BIM/SAM_OCCT/issues/96)

## Change

The ordinary Extend3D attempt remains first. The plane-ops paths verify coverage in the wall plane by comparing missing material with the operation tolerance and matching existing opening outlines one to one. If an ordinary scalar or footprint extension cannot be accepted, one retry can weld an exterior chain of short edges. It compares each stored, unrounded vertex with its replacement and refuses a move above five times the operation tolerance. It preserves the input openings and checks that any loss during the weld lies within the edited boundary band.

The sloped cap uses its existing column-wise operation and scalar fallback, with coverage checked before adoption. A two-ended footprint calculation works on local faces and commits geometry, counters and diagnostics after both ends succeed. A final coverage refusal leaves the face unchanged and emits one Warning through the existing diagnostics adapter. Ordinary invalid targets retain their previous no-result handling. Rectangular paths, no-op margins, native code and published interfaces stay as before. [SAM#245](https://github.com/SAM-BIM/SAM/issues/245) covers the generic Split contract separately.

The guard handles the existing polygonal plane-ops paths. SAM's scalar Extend requires a segmentable exterior at entry. The scalar and cap paths finish by reconstructing a polygonal face, for which SAM's existing polygon containment method requires segmentable internal loops. A polygonal door may share the wall base in SAM. For coverage only, the guard checks that the shell and holes are independently valid, the shell covers each hole, and the hole interiors do not overlap. It then subtracts the holes to obtain valid contiguous wall material while preserving and comparing the door's actual source and result loops. Curved-ring extension needs separate engineering. The guard returns "not preserved" for any exterior or opening it cannot turn into points, so such a face would be refused with the Warning rather than extended. No such face can currently reach this code: `Face3D.Create` with a polygonal exterior throws `NotImplementedException` for a non-segmentable opening such as `Circle2D`, and the ordinary `Face3D.Extend` ends in that same call. This was checked in the local SAM workspace source, not in the pinned build above.

## Validation

| Check | Result |
|---|---|
| Full Release unit project | 1,481/1,481 passed, including 14 focused tests. Boundary cases straddle the displacement limit using unrounded input. The door case failed on the initial guard and passes with its opening in the original position. |
| Native synthetic motion suite | Control 3/9, with six room-loss cases before the fix. Final candidate 9/9 with no skips, four rooms of 120 m³ within 0.001 m³ and four expected shared-room relationships under every motion. |
| Supporting native baseline comparison | 83 matched by name and outcome, with 59 passing and the same 24 inherited failure messages on control and candidate after normalisation. Zero skips. |
| Full native integration project (2026-12-11) | Whole `SAM.OCCT.IntegrationTests` project, Release, no filter, 523 tests, run once on the candidate and once on the control. Source and tests are identical to PR head `3ee8b2627e21016f14456ba2986ccc083a612329` (only this document differs from tested `0fb40ed8`). The control is the base `SnappedPanel.cs` from `44259018` with the same tests. Candidate 497 passed, 24 failed, 2 skipped. Control 491 passed, 30 failed, 2 skipped. The six extra control failures are the six `Extend3DRepresentationInvarianceIntegrationTests` motion cases that this PR fixes. All 24 candidate failures also fail on the control with the same normalised message (GUIDs and elapsed times removed), so none is new. The two skips are environmental on both sides: the missing-native test does not apply when native is present, and `SAM_OCCT_LARGE_PANEL_FIXTURE` is not set. Native pins `SAM.Occt.Native.dll` `438089f8635188c7` and `TKBO.dll` `1fa732fe94449fe9` were unchanged after the runs. The run used isolated `APPDATA`. TRX files: `work/occt-96-validation/full-native-3ee8b26/`. |
| Grasshopper contract project | 43/43 passed with zero skips. Built the missing sibling bridge and Rhino assemblies from an archived copy of pinned SAM with deployment targets removed in that copy, then staged only those assemblies in the isolated dependency folder. |

Set `APPDATA` to isolated scratch storage. Supply pinned sibling SAM and SAM_Solver builds and the native dependency closure in the worktree's `build` directory. From the SAM_OCCT root run:

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release --logger trx
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter FullyQualifiedName~Extend3DRepresentationInvarianceIntegrationTests --logger trx
$filter = 'FullyQualifiedName~Extend3DCensusIntegrationTests|FullyQualifiedName~Extend3DPlaneTargetIntegrationTests|FullyQualifiedName~WorkflowParityIntegrationTests|FullyQualifiedName~GoldenMasterIntegrationTests|FullyQualifiedName~PostMergeGuardIntegrationTests|FullyQualifiedName~NineSpaceWallCaptureIntegrationTests|FullyQualifiedName~CreateSpacesIntegrationTests|FullyQualifiedName~Extend3DRegressionIntegrationTests|FullyQualifiedName~PR61Face3DHomeParityTests'
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter $filter --logger trx
dotnet test Testing/SAM.OCCT.GrasshopperTests/SAM.OCCT.GrasshopperTests.csproj -c Release -p:SAM_OCCT_SKIP_NATIVE_BUILD=true --logger trx
```

GitHub checks at head `3060fbbff13f1a9b80f752a2bdc920213180d356`: Build (Windows) and the SPDX header check passed. The Build job runs the unit tests; the native integration tests skip there because the native library is absent, so the native results above are local only.

Machine-local evidence is in `work/occt-96-validation`. It is not committed. To reproduce elsewhere, copy that folder and the pinned `build` directories of SAM, SAM_Solver and SAM_OCCT, or rebuild them at the SHAs listed under Status. It includes the door fail-first, final unit and pinned motion TRX, the paired native control and candidate TRX and comparison, and the managed/native hash manifest. The same native `SAM.Occt.Native.dll` (`438089f8635188c7`) and `TKBO.dll` (`1fa732fe94449fe9`) pins were checked before and after the paired runs. The Grasshopper build target initially rebuilt the native bridge. The hash check caught this before the paired run, and the final runs used the restored pin. The native comparison normalises only GUIDs and elapsed times in failure text.

## Independent review

The independent reviewer reproduced the initial refusal with a door opening sharing the wall base and verified the corrected solver against the same probe. The corrected face retained the opening and extended to the expected height. The reviewer also checked that the guard rejects disjoint material, out-of-bounds or overlapping holes, and a result that replaces the opening with an exterior notch. The coordinator verified the final Grasshopper and pinned native test receipts.

## Next validation

Replay the combined Clean3D-to-Extend3D path after the A change lands. This validation used synthetic and repository fixtures. The private building route, publication baseline and production deployment are separate.

Generated by Michal Dengusiak and CodeClaude
