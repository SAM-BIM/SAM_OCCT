# SAMOCCT component surface (Q4)

**Status:** implemented and tested locally; PR into `sow/2026-Q4` awaiting owner review.
Branch `feat/component-surface-q4`, from `sow/2026-Q4` `1479cf6`. Validated content SHA `7a28499`.

Covers items PR1, PR3 and PR4 of the 2026-12-28 component review plan (machine-local, not in Git) as one pull
request with one commit series per item. The `ValidateSpaces` sloped-roof work (PR2) is a separate pull request.

## Work completed

| Commit | Item | Change |
|---|---|---|
| `e602872` | PR1 | `SAMOCCT.Validate` validates each shell on its own and combines the reports (0.1.0 → 0.2.0). |
| `f8159a3` | PR3 | `SAMOCCT.CreateAdjacencyClusterByShells` follows the diagnostics standard and gains `diagnosticDetail_` (0.6.1 → 0.7.0). |
| `59ba06e` | PR4 | Ribbon exposure for the components. |
| `58ce90a` | PR4 | Tooltip corrections, patch version bumps. |
| `46155ef` | PR4 | `ReviewRoomSkinGaps` finds its ports by name. |
| `7a28499` | PR4 | Exposure test leaves `ValidateSpaces` to its own pull request. |

GUIDs, existing port names, order, access and defaults are unchanged. No native or library (`SAM_OCCT/`) code changed.

## Decisions and behaviour changes

### Validate

- A shell is one `_geometry` item that converts to a shell with two or more faces. Each is sewn and validated alone,
  with the same face-set call as before, so a single shell reports exactly as before.
- One-face items (loose `Face3D`, panel, single surface) and mesh triangles stay **one pooled face set**. A one-face
  item converts to a "shell" in SAM, so without this rule loose faces would each be validated alone.
- With more than one set, every `Issues` line starts `Input N:` and every `Diagnostics` line reads
  `CODE: Input N: message` (`Loose faces (input 1, 2):` for the pooled set). `N` is the zero-based `_geometry` index.
  `IssueLocations` stays aligned with `Issues`. With one set there is no prefix.
- If one set's native call fails: `Successful`, `IsValid` and `IsWatertight` are False, a Warning names the input, and
  the other sets still report.
- Changed: open polysurfaces that only close **together** were pooled before and are now each reported open.
- Changed: overlaps **between** two shells are no longer reported (they were only found because shells were pooled).
- The `IEnumerable<Shell>` query overload was not used: it builds all shells into one topology.
- Reproduced before the fix: three adjacent unit boxes pooled into one face set give `IsValid=false`, 18 issues.

### CreateAdjacencyClusterByShells

- Severity is set where each line is produced. Info no longer raises balloons; Warnings and Errors are grouped runtime
  messages. Before, every line was a Remark, or a Warning when the build failed.
- Default output is now Summary: timing, sewing and metadata lines need `diagnosticDetail_` 1 or 2.
  Mesh welding and Brep meshing lines stay at Summary because they change the input.
- Build geometry, the cluster and `Successful` are unchanged.

### Component surface

| Exposure | Components |
|---|---|
| primary | `SolveRooms`, `CreateAdjacencyClusterByShells` |
| secondary | `ReviewRoomSkinGaps`, `MergeSmallSpaces`, `MergeCoplanarAdjacencyCluster`, `Validate`, `ShellsRepair` |
| tertiary | advanced solver workflow and geometry toolkit |
| hidden | `CreateTower`, legacy `AutoTune3D`, `MergeSmallShells`, `MergeCoplanarFace3Ds`, `MergeCoplanarShells`, `MergeCoplanarPanels` |

The full list is pinned by `ComponentExposureTests`. Hidden components still load from saved definitions.
`ValidateSpaces` is not edited here; the sloped-roof pull request sets it to secondary.
No icons changed. Saved definitions will show the usual "newer version available" label on bumped components.

## Files changed

- `Grasshopper/**/Component/SAMOCCT*.cs`: exposure on all except `SAMOCCTValidateSpaces.cs`; behaviour or text in
  `Validate`, `CreateAdjacencyClusterByShells`, `ReviewRoomSkinGaps`, `SolveRooms`, `Solve3D`, `CreateAdjacencyCluster`,
  `MergeSmallSpaces`, `CreateShellsFromVerticalFace3Ds`.
- `Testing/SAM.OCCT.GrasshopperTests`: new `ValidateComponentTests`, `ByShellsDiagnosticsTests`,
  `ComponentExposureTests`; version assertions and one `ReviewRoomSkinGaps` port test updated.

## Validation (local, 2026-12-28, Windows, .NET SDK 10.0.401)

**CI does not run `Testing/SAM.OCCT.GrasshopperTests`**, so a green check does not cover these changes.

| Suite | Result | At |
|---|---|---|
| Grasshopper (all, native available) | 84 passed, 0 failed, 0 skipped | `7a28499` |
| Unit (all) | 2537 passed | `46155ef` (later commit is Grasshopper test only) |
| Integration, filtered | 105 passed | `46155ef` |

```powershell
dotnet build Testing\SAM.OCCT.GrasshopperTests\SAM.OCCT.GrasshopperTests.csproj -c Release -m:1 -p:NuGetAudit=false -p:RunAnalyzers=false
```

```powershell
dotnet test Testing\SAM.OCCT.GrasshopperTests\SAM.OCCT.GrasshopperTests.csproj --no-build -c Release -m:1
```

Repeat for `SAM.OCCT.UnitTests` and `SAM.OCCT.IntegrationTests`; the integration filter was
`FullyQualifiedName~OutlinePanelTypeIntegrationTests|FullyQualifiedName~RoomSmallPieceIntegrationTests|FullyQualifiedName~OpenRoomCheckIntegrationTests|FullyQualifiedName~AdjacencyClusterMeshInputIntegrationTests`.

Prerequisites (machine-local): sibling `SAM` (`74c670199`) and `SAM_Solver` (`a208875`) built; native DLLs in `build/`
(copied from the main checkout); `SAM_OCCT_SKIP_NATIVE_BUILD=true`. Builds ran with `APPDATA` and `USERPROFILE`
redirected to a scratch folder so nothing deployed to the real `%APPDATA%\SAM`. The redirected profile needs a copy of
`Documents\SAM\resources`; without it 63 of the 105 integration tests fail on empty construction names.

## Open items

- Not checked on a live Grasshopper canvas: ribbon grouping, balloons, and saved `.gh` files with the new input.
- `SolveRooms` and `CreateAdjacencyClusterByShells` tooltips point to `docs/Modeling-Guide.md`, which does not yet
  describe them that way. The documentation pull request must cover it.
- Not addressed (plan section 6): `CreateAdjacencyClusterByShells` types panels against world Z, so tilted shell
  input may be mis-typed.

## Next step

Owner review. After this and the sloped-roof pull request merge: documentation and committed chain tests.
