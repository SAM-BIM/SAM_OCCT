[![Build (Windows)](https://github.com/SAM-BIM/SAM_OCCT/actions/workflows/build.yml/badge.svg?branch=sow/2026-Q2)](https://github.com/SAM-BIM/SAM_OCCT/actions/workflows/build.yml)
[![Installer (latest)](https://img.shields.io/github/v/release/SAM-BIM/SAM_Deploy?label=installer)](https://github.com/SAM-BIM/SAM_Deploy/releases/latest)

# SAM_OCCT

<a href="https://github.com/SAM-BIM/SAM">
  <img src="Grasshopper/SAM.Core.Grasshopper.OCCT/Resources/SAM_OCCT.png"
       align="left" hspace="10" vspace="6">
</a>

**SAM_OCCT** is part of the **SAM (Sustainable Analytical Model) Toolkit** -
an open-source collection of tools designed to help engineers create, manage,
and process analytical building models for energy and environmental analysis.

This repository provides **integration between SAM analytical/geometry workflows
and Open CASCADE Technology (OCCT)**, enabling robust closed-shell, boolean,
cell-complex, and adjacency-cluster operations to be executed through SAM and
Grasshopper components.

The integration supports native OCCT solid creation, shell operations, result
decoding, and direct SAM analytical topology reconstruction, and is intended to
be used alongside the SAM core libraries and related SAM-BIM modules.

Welcome - and let's keep the open-source journey going.

---

## Projects

- `SAM.Core.OCCT`: build options and diagnostics.
- `SAM.Geometry.OCCT`: managed geometry API and native interop.
- `SAM.Analytical.OCCT`: analytical adjacency-cluster creation from OCCT/SAM geometry.
- `SAM.Geometry.Grasshopper.OCCT`: geometry Grasshopper components.
- `SAM.Analytical.Grasshopper.OCCT`: analytical Grasshopper components.
- `native/SAM.Occt.Native`: C ABI and CMake-based OCCT implementation.

The native bridge is intentionally narrow. C++ performs OCCT solid creation,
boolean operations, repair, and result decoding. SAM model reconstruction stays
in C#.

## Start Here: Two Entry Points

| You have | Start with |
| --- | --- |
| Room boundary `Panels` (walls, floors, roofs) of one building, in metres | `SAMOCCT.SolveRooms` |
| Closed room volumes: SAM `Shell`s, closed Breps or meshes | `SAMOCCT.CreateAdjacencyClusterByShells` |

Both give a SAM `AdjacencyCluster`. The fix tools then act on the panels, shells or
cluster you actually have:

```text
Panels -> [ReviewRoomSkinGaps] -> SolveRooms ----------------------+
                                                                  +-> AdjacencyCluster
Shells / Breps / meshes -> CreateAdjacencyClusterByShells --------+   -> [MergeSmallSpaces]
   (repair first if needed: Validate -> ShellsRepair)                 -> [MergeCoplanarAdjacencyCluster]
                                                                      -> ValidateSpaces
```

The full workflow, its limits and the advanced components are described in
[`docs/Modeling-Guide.md`](docs/Modeling-Guide.md).

## Component Reference

Components are in the Grasshopper `SAM` tab, `OCCT` panel. Entry points are shown
first, the fix tools second and the rest third. Hidden components no longer appear
on the ribbon but still load from saved definitions. Most components do nothing
until `_run` is `true`. Inputs starting with `_` are normally required, inputs
ending with `_` are optional. A port marked `*` is hidden until you add it (see
[Voluntary ports](#voluntary--hidden-grasshopper-ports)).

### Entry points

| Component | What it does | Key inputs | Main outputs |
| --- | --- | --- | --- |
| `SAMOCCT.SolveRooms` | Solves the rooms of one building from its boundary panels. Only a geometry candidate that passes its checks is published. | `_panels`, `_workflow_`, `_expectedRooms_`, `_closeGaps_`, `_alignment_*`, `bucketBetweenLevels_*`, `_run` | `AdjacencyCluster`, `Diagnostics`, `Successful`, `Workflow`, `RoomCount`, `SharedWalls` |
| `SAMOCCT.CreateAdjacencyClusterByShells` | Builds a cluster from closed space volumes, one input item per space. | `_shells`, `spaces_`, `names_`, `meshInput_*`, `sew_*`, `meshDeflection_*`, `weldMesh_*`, `elevationGround_*`, `minArea_*`, `tolerance_*`, `fuzzyTolerance_*`, `maxDistance_*`, `maxAngle_*`, `diagnosticDetail_*`, `_run` | `AdjacencyCluster`, `Diagnostics`, `Successful` |

### Fix tools

| Component | What it does | Key inputs | Main outputs |
| --- | --- | --- | --- |
| `SAMOCCT.ReviewRoomSkinGaps` | Lists gaps between parallel room surfaces that may be a missing wall or slab, for approval one by one ([guide](documentation/ReviewRoomSkinGaps.md)). | `_panels`, `_searchDistance_`, `_includeCovered_`, `_applyApproved_`, `_run` | `Panels`, `First`, `Second`, `Gaps`, `TrialBuckets`, `Review`, `Diagnostics` |
| `SAMOCCT.MergeSmallSpaces` | Merges tiny spaces into an adjacent larger space. | `_adjacencyCluster`, `minArea_`, `minVolume_*`, `mergeMode_*`, `allowMergeExternal_*`, `protectedSpaces_*`, `tolerance_*`, `_run` | `adjacencyCluster`, `mergedSpaces`, `unmergedSmallSpaces`, `report`, `Successful` |
| `SAMOCCT.MergeCoplanarAdjacencyCluster` | Merges coplanar panels of the same type, construction and space adjacency; apertures are re-hosted. | `_adjacencyCluster`, `angleTolerance_*`, `tolerance_*`, `_run` | `AdjacencyCluster`, `Diagnostics`, `Successful` |
| `SAMOCCT.ValidateSpaces` | Compares the cluster with the Spaces you expect. It changes nothing. | `_adjacencyCluster`, `_expectedSpaces`, `sourcePanels_*`, `doubleHeightSpaces_*`, `levelBand_*`, `bucketBetweenLevels_*`, `_run` | `Report`, `Valid` and typed outputs* |
| `SAMOCCT.Validate` | Reports why geometry is invalid or not watertight, with a point at each problem. | `_geometry`, `checkSelfIntersections_*`, `tolerance_*`, `_run` | `IsValid`, `IsWatertight`, `IssueLocations`, `Issues`, `Diagnostics`, `Successful` |
| `SAMOCCT.ShellsRepair` | Rebuilds each closed shell on its own and removes sliver faces below `minArea_`. It does not close open surfaces. | `_shells`, `minArea_`, `tolerance_*`, `fuzzyTolerance_*`, `_run` | `Shells`, `Diagnostics`, `Successful` |

### Advanced and legacy (not entry points)

| Component | What it does | Key inputs | Main outputs |
| --- | --- | --- | --- |
| `SAMOCCT.CreateAdjacencyCluster` | Builds a cluster from panels that already bound closed rooms. | `_panels`, `spaces_*`, `cellComplex_*`, `mergeCoplanarBeforeBuild_*`, `_run` | `AdjacencyCluster`, `Diagnostics` |
| `SAMOCCT.RecoverDeclaredPanels` | Recovers a geometry-only cluster from panels with declared surface positions, or from separate room skins. | `_panels`, `_joinRoomSkins_`, `_run` | `AdjacencyCluster`, `Diagnostics` |
| `SAMOCCT.Solve3D` | The full 3D panel solver (clean, fill, extend, native resolve). `_joinRoomSkins_` is the older room-skin route. | `_panels`, `bucket_`, `_joinRoomSkins_*`, `_run` | `Panels`, `NakedPoints`, `Slits`, `Diagnostics` |
| `SAMOCCT.Clean3D` | Step 1 of the panel solver: clean bucket only. | `_panels`, `bucket_`, `closeGapsUpTo_`, `_run` | `Panels`, `Slits`, `SlitPanels`, `Diagnostics` |
| `SAMOCCT.Extend3D` | Step 2 (managed): fill floors and roofs, extend walls, before the split. | `_panels`, `bucket_`, `alignColinearOffset_`, `doubleWallGap_`, `closeGapsUpTo_`, `_run` | `Panels`, `OpenPanels`, `OpenEnds`, `ExtendReport` |
| `SAMOCCT.AutoTune3D (Discover)` | Sweeps solver settings and reports the best set. | `_panels`, `_band`, `_fill`, `_bucket`, `_discover`, `_run` | `Panels`, `Report`, `Band`, `Fill`, `Bucket` |
| `SAMOCCT.AutoTune3D` (hidden) | Legacy bounded rounds of measured wall extension. | `_panels`, `minBucketSize_`, `_run` | `Panels`, `NakedPoints`, `Diagnostics` |
| `SAMOCCT.CreateTower` (hidden) | Test component: a twisted, zoned tower. | `_height`, `_floors`, `_run` | `AdjacencyCluster` |

### Geometry toolkit

| Component | What it does | Key inputs | Main outputs |
| --- | --- | --- | --- |
| `SAMOCCT.CreateShells` | Closed shells from boundary faces. | `_face3Ds`, `sewBeforeBuild_*`, `glueMode_*`, `_run` | `Shells` |
| `SAMOCCT.CreateShellsFromVerticalFace3Ds` | Closed shells from vertical walls only; floors and roofs are generated. | `_face3Ds`, `elevations_*`, `roofMode_*`, `_run` | `Shells`, `Face3Ds` |
| `SAMOCCT.ExtrudeFootprints` | One closed shell per footprint and storey height. | `_footprints`, `_height`, `_run` | `Shells` |
| `SAMOCCT.Sew` | Sews near-touching faces into the tightest shell. | `_face3Ds`, `sewingTolerance_`, `_run` | `Shells` |
| `SAMOCCT.TriangulateSurface` | Planar faces from non-planar surfaces. | `_surfaces`, `linearDeflection_`, `_run` | `Face3Ds` |
| `SAMOCCT.ShellsUnion` | Merges touching or overlapping shells. | `_shells`, `_run` | `Shells` |
| `SAMOCCT.ShellsDifference` | Subtracts cutter volumes. | `_shells`, `_cutterShells`, `_run` | `Shells` |
| `SAMOCCT.ShellsIntersection` | Keeps the overlap of shells and tool shells. | `_shells`, `_toolShells`, `_run` | `Shells` |
| `SAMOCCT.ShellsSplit` | Splits overlapping shells into adjacent pieces. | `_shells`, `silverSpacing_*`, `_run` | `Shells` |
| `SAMOCCT.ShellsOffset` | Offsets each shell outward or inward. | `_shells`, `_offset`, `_run` | `Shells` |
| `SAMOCCT.ShellsThicken` | Hollows each shell into a wall of given thickness. | `_shells`, `_thickness`, `_run` | `Shells` |
| `SAMOCCT.ShellsImprint` | Splits shared boundaries into matching sub-faces. | `_shells`, `_run` | `Shells` |
| `SAMOCCT.ShellsSectionByPlane` | Sections shells by planes. | `_shells`, `planes_`, `_run` | `Face3Ds`, `Shells` |
| `SAMOCCT.ShellsDistance` | Minimum distance between two shell sets. | `_shells`, `_otherShells`, `_run` | `Distance`, `PointOnShells`, `PointOnOtherShells` |
| `SAMOCCT.PanelsFromShells` | Analytical panels from shell faces. | `_shells`, `silverSpacing_*`, `_run` | `Panels` |
| `SAMOCCT.ExportSTEP` / `SAMOCCT.ExportIGES` | Writes shells to a file. | `_shells`, `_path`, `_run` | `Successful` |
| `SAMOCCT.ImportSTEP` / `SAMOCCT.ImportIGES` | Reads shells from a file. | `_path`, `_run` | `Shells` |
| `SAMOCCT.MergeSmallShells` (hidden) | Fuses tiny shells into a neighbour. | `_shells`, `minArea_`, `_run` | `Shells` |
| `SAMOCCT.MergeCoplanarFace3Ds` (hidden) | Merges coplanar faces. | `_face3Ds`, `_run` | `Face3Ds` |
| `SAMOCCT.MergeCoplanarShells` (hidden) | Merges each shell's coplanar faces. | `_shells`, `_run` | `Shells` |
| `SAMOCCT.MergeCoplanarPanels` (hidden) | Merges coplanar panels of one type and construction. | `_panels`, `_run` | `Panels` |

## Voluntary / Hidden Grasshopper Ports

Some inputs and outputs are not visible on a newly placed component. Zoom in on the
component until the `+` markers appear and click one to add the port. The ones most
often needed:

| Component | Hidden ports |
| --- | --- |
| `SolveRooms` | `_alignment_`, `bucketBetweenLevels_` |
| `CreateAdjacencyClusterByShells` | `elevationGround_`, `minArea_`, `tolerance_`, `fuzzyTolerance_`, `meshInput_`, `sew_`, `meshDeflection_`, `weldMesh_`, `diagnosticDetail_` |
| `ReviewRoomSkinGaps` | `approvedPairs_` and `ApprovalKeys` (older definitions only) |
| `MergeSmallSpaces` | `minVolume_`, `mergeMode_`, `allowMergeExternal_`, `protectedSpaces_`, `tolerance_` |
| `ValidateSpaces` | `sourcePanels_`, `doubleHeightSpaces_`, `levelBand_`, `bucketBetweenLevels_`; all outputs except `Report` and `Valid`, including `UnverifiedSpaces` and `MissingSpaces` |
| `Validate` | `checkSelfIntersections_`, `tolerance_` |
| `ShellsRepair` | `tolerance_`, `fuzzyTolerance_` |

## How The Cluster Is Built

The native bridge creates closed cells with OCCT, decodes cell-face ownership into SAM
geometry and builds the analytical `AdjacencyCluster` directly from that topology when
possible (`SAM_OCCT_ANALYTICAL_DIRECT_SUCCESS`), falling back to the SAM geometric
rebuild otherwise (`SAM_OCCT_ANALYTICAL_DIRECT_FALLBACK`).
`CreateAdjacencyClusterByShells.minArea_` is a **post-build panel filter**: every shell
face is kept for the volume build so the cell stays closed, and faces below `minArea_`
are not turned into SAM panels.

The direct `Solve3D` -> `CreateAdjacencyCluster` handoff through `cellComplex_` is
described in `docs/CELLCOMPLEX_FIRST_HANDOVER.md` and `TESTING.md`.

### Tolerances And Key Inputs

- `tolerance_`: base model tolerance (e.g. 1 mm / `0.001` for meters).
- `fuzzyTolerance_`: OCCT tolerance for fusing near-touching faces/edges.
- `silverSpacing_`: snap distance used to remove sliver geometry.
- `linearDeflection_` / `angularDeflection_`: OCCT meshing deflection used by
  `SAMOCCT.TriangulateSurface` (panel size / curvature control).
- `minArea_` / `minVolume_`: thresholds for small faces, spaces or cells.

## Modeling Guide

See `docs/Modeling-Guide.md` for the two entry-point workflows, tolerance guidance, and volume-modeling rules for reliable OCCT cell
creation.

## Build

Close Rhino/Grasshopper before rebuilding so files in `%APPDATA%\SAM` are not
locked.

```powershell
dotnet build SAM_OCCT.sln /p:RestorePackages=false
```

`SAM.Geometry.Grasshopper.OCCT` runs `build-native.ps1` before build, so the
native `SAM.Occt.Native.dll` is rebuilt and copied with the managed assemblies.
Set `SAM_OCCT_SKIP_NATIVE_BUILD=true` to skip the native step for managed-only
builds.

The native build writes runtime files to:

```text
SAM_OCCT\build
%APPDATA%\SAM
```

## Testing

SAM_OCCT uses a two-tier test method (xUnit):

- **Unit tests** (`Testing/SAM.OCCT.UnitTests`) — fast, no native library
  required, and independent of host DLL state. They cover build options,
  diagnostics, the managed native-input serializer, and the `Query` input guard
  clauses.
- **Integration tests** (`Testing/SAM.OCCT.IntegrationTests`) — drive the real
  OCCT boolean/cell-complex operations, plus the graceful "native missing"
  contract. Each test is gated on native availability, so the suite never fails
  an OCCT-less agent (boolean-op tests skip without the library; the
  native-missing test skips with it). This project also runs uploaded `*.sam`
  geometry fixtures (see `Testing/SAM.OCCT.IntegrationTests/Fixtures`) through
  the OCCT cell-complex builder.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj
```

Unit tests run on every PR via the Build workflow (coverage is collected and
uploaded as an artifact). See `TESTING.md` for the conventions and how to run
the integration tests against a built native library.

## First-time setup on a new machine (native OCCT)

To build the native engine (`SAM.Occt.Native.dll` + the OCCT runtime) so OCCT
operations work in Rhino/Grasshopper, a machine needs **three** things. Without
them the managed assemblies still build, but OCCT calls take the missing-native
path (`NativeAvailable == false` / `SAM_OCCT_NATIVE_MISSING`).

1. **Visual Studio with the "Desktop development with C++" workload.** This
   provides the MSVC compiler, CMake, Ninja, and vcpkg. Any version works -
   `build-native.ps1` auto-detects it via vswhere (VS 2019/2022/2026). Without
   this workload there is no C++ compiler and the native build cannot run.

2. **The prebuilt OpenCASCADE SDK**, extracted to `C:\OCCT`. Download
   `opencascade-8.0.0-vc14-64-combined.zip` from this repo's
   [Releases](../../releases) (tag `occt-sdk-8.0.0-vc14-64`) and extract so the
   layout is:

   ```text
   C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\inc
   C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\win64\vc14\lib
   C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\win64\vc14\bin
   C:\OCCT\occt-8.0.0\3rdparty-vc14-64
   ```

   `build-native.ps1` auto-detects this path and builds CMake directly against
   the SDK (no vcpkg manifest-mode source build).

3. **A Windows Defender exclusion for the workspace** (recommended). Defender
   has been observed to false-positive and quarantine freshly built SAM DLLs
   (e.g. `SAM.Analytical.Grasshopper.dll`), which then breaks dependent builds.
   In an elevated PowerShell:

   ```powershell
   Add-MpPreference -ExclusionPath "<path to your GitHub\SAM-BIM checkout>"
   ```

After that, build SAM_OCCT normally (via the IDE or `BuildAlls`) and the native
step runs automatically. Set `SAM_OCCT_SKIP_NATIVE_BUILD=true` only when you
deliberately want a managed-only build.

## OCCT SDK

`build-native.ps1` auto-detects the default local SDK layout shown above, and
auto-detects the Visual Studio toolchain (CMake/vcpkg/generator) for whichever
VS version is installed.

Manual native build:

```powershell
.\build-native.ps1 -SkipVcpkgInstall
```

Explicit SDK paths can also be supplied:

```powershell
.\build-native.ps1 `
  -SkipVcpkgInstall `
  -OpenCascadeIncludeDir "C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\inc" `
  -OpenCascadeLibraryDir "C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\win64\vc14\lib" `
  -OpenCascadeRuntimeBin "C:\OCCT\occt-8.0.0\opencascade-8.0.0-vc14-64\win64\vc14\bin" `
  -ThirdPartyRuntimeRoot "C:\OCCT\occt-8.0.0\3rdparty-vc14-64"
```

If using vcpkg, `build-native.ps1` can install the `opencascade` dependency
from `vcpkg.json`. If Windows policy blocks vcpkg's downloaded tools, provide
an approved Ninja executable with `-NinjaPath`.

## Deployment (SAM_Deploy installer)

SAM_OCCT ships as part of the SAM-BIM installer. It is referenced as a submodule
of `SAM_Deploy` (tracking `sow/2026-Q2`) and built there in two halves:

- **Managed assemblies + Grasshopper components** are built by
  `BuildAll_Release_net.csproj` right after `SAM` (references resolve against the
  sibling `SAM\build\*.dll`). The `.OCCT` Grasshopper post-build copies the DLLs
  and `.gha` files into `%APPDATA%\SAM`, which the installer packages.
- **The native engine** (`SAM.Occt.Native.dll` + the OpenCASCADE `TK*.dll`
  runtime) is built by a dedicated step in `SAM_Deploy/.github/workflows/installer.yml`.
  Because OpenCASCADE is not on the GitHub runner, that step does **not** build it
  from source via vcpkg. Instead it drives CMake directly against a **prebuilt
  OCCT 8.0 SDK** (no vcpkg manifest-mode build), then deploys the wrapper plus the
  `TK*.dll` / third-party runtime into `%APPDATA%\SAM` so it is packaged alongside
  the managed assemblies.

The SDK is fetched from the `OCCT_SDK_URL` repository secret on `SAM_Deploy` — a
hosted zip of the official OpenCASCADE 8.0.0 vc14 64-bit package (LGPL, so the
runtime DLLs are redistributable). It is cached on the runner under `C:\OCCT`
(cache key `occt-sdk-8.0.0-vc14-64`), matching the local SDK layout above. If the
secret is unset, the native step **skips with a warning**: the managed assemblies
and Grasshopper nodes still ship, but `SAM.Occt.Native.dll` is absent, so OCCT
operations take the missing-native path (`NativeAvailable == false` /
`SAM_OCCT_NATIVE_MISSING`) until the engine is present. (Native status 64 is a
different failure mode — it means the library loaded but the STEP/IGES Data
Exchange DLLs are missing.)

This mirrors SAM_OCCT's own `build.yml`, which sets `SAM_OCCT_SKIP_NATIVE_BUILD=true`
and validates the managed assemblies + (native-gated) tests only.

## Native Operations

The native bridge currently uses:

- `BOPAlgo_MakerVolume` for face/panel sets and shell repair.
- `BRepPrimAPI_MakePrism` for footprint extrusion.
- `BOPAlgo_Builder` (General Fuse) for shell imprinting / second-level space boundaries.
- `BRepOffsetAPI_MakeOffsetShape` (PerformByJoin) for shell offset, and the same offset cut against the original (`BRepAlgoAPI_Cut`) for wall thickening.
- `BRepAlgoAPI_Fuse` for shell union.
- `BRepExtrema_DistShapeShape` for shell-to-shell distance / gap detection.
- `BRepAlgoAPI_Cut` for shell difference.
- `BRepAlgoAPI_Common` for shell intersection.
- `ShapeFix_Shape` before result decoding.

## Licensing

SAM_OCCT is licensed as LGPL-3.0-or-later.

OCCT is LGPL-2.1 with an additional exception. SAM_OCCT dynamically links OCCT
through `SAM.Occt.Native`. Before distributing OCCT DLLs with any installer,
include OCCT notices, license text, source-location information, and replacement
instructions.

See `LICENSE`, `NOTICE`, `THIRD_PARTY.md`, and `COPYRIGHT_HEADER.txt`.
