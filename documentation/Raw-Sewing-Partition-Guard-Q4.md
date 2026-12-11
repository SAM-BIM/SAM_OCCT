# Raw sewing and room partition guard (SAM_OCCT #94)

Local draft candidate for `sow/2026-Q4`. Tested source and tests are at
`234c2c912976576fc22915803c0bb07dce2be949` on base
`41db061193c8ffe103e3c02f00e1e458b806565b`. Hosted checks and independent PR review are pending.

## Change

The raw solver opts into a new ABI 5 export that preserves loose faces after native sewing.
The existing 57 SAM exports remain available. Managed sewing and solid production keep their
existing entry points. Before adopting a raw result, the solver checks all input faces for
partitions spanning a candidate cell and falls back to the existing managed route when it
finds one. This geometric check addresses the observed missing dividers and can still
miss other partition defects.

## Local validation

- The translated flat fixture retained all 22 rooms across three input orders, with matching
  centres and volumes and no naked edges. Face3D-home rejected the 18-room raw candidate and
  returned the 20-room managed result, matching the forced-managed room signatures.
- PR49-Test2 returned 44 rooms instead of the ABI 4 control's 42. The direct rebuild also
  returned 44, with all candidate centres and volumes matching within 0.0001 m and 0.0001 m³.
  The candidate covered both previously missing input faces and kept zero naked edges.
  This supports updating the historical 43-room assertion for the current ABI 5 build.
- The saved ABI 4 Q4 control had 497 passes, 24 failures and two skips. The full candidate
  comparison had 504 passes, 21 inherited failures with matching diagnostics and two skips.
  It combines 519 saved results with eight passing reruns on the final test assembly.
  The reruns cover the ABI stamp, all three clean PR49 cases and the four added regressions.
- Managed Release unit tests passed 1,481 of 1,481.

## Reproduce

Build the sibling dependencies from SAM `4a43dc41` and SAM_Solver `fd63b467`, then build
the native bridge using the repository instructions. The local ABI 5 bridge SHA-256 was
`c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d`.
The OCCT toolkit DLL hashes matched the ABI 4 control.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --logger trx
```

Machine-local evidence is under `work/occt-94-raw-only/` in the coordination workspace.
`partition-check/` contains the focused fixture and legacy controls, `native-remainder/`
contains the full comparison and PR49 probes, and `draft-validation/` contains the final
TRX files, command and assembly hashes. Review the ABI 5 distribution path before release.
