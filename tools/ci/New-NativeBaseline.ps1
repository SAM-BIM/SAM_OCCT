<#
  New-NativeBaseline.ps1 - SAM-BIM/SAM_OCCT#92: derive the known-outcome baseline and test inventory from a reference run

  Derives native-test-baseline.json (schema sam-occt-native-baseline/2) and the test inventory
  (every test id of the reference run, one per line) from a reference .trx, plus older .trx runs
  for history only (oldest first). Each non-passing test of the reference run becomes one entry;
  group, candidate investigation and note come from the ordered rule table (first match wins).
  Refuses to write when an entry is unclassified or a test id appears twice in the reference run.

  Usage:
    .\New-NativeBaseline.ps1 -Reference ref.trx -History a.trx,b.trx -Out native-test-baseline.json `
        -InventoryOut native-test-inventory.txt -SamOcctSha <sha> -SamSha <sha> -SamSolverSha <sha> `
        -NativeSha256 <sha256> -Configuration Debug -Description "..."
#>
param(
    [Parameter(Mandatory = $true)][string]$Reference,
    [string[]]$History = @(),
    # Public labels (e.g. "2026-11-03 efdba56") used instead of local file names in firstSeen/history.
    [string[]]$HistoryLabels = @(),
    [string]$ReferenceLabel = "",
    [Parameter(Mandatory = $true)][string]$Out,
    [Parameter(Mandatory = $true)][string]$InventoryOut,
    [string]$SamOcctSha = '', [string]$SamSha = '', [string]$SamSolverSha = '',
    [string]$NativeSha256 = '', [string]$Configuration = '', [string]$Description = '',
    [string]$Updated = (Get-Date -Format 'yyyy-MM-dd')
)
$ErrorActionPreference = 'Stop'
function Get-FullPath([string]$p) { return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($p) }
function Get-Signature([string]$m) {
    # MUST stay identical to Get-Signature in Compare-NativeBaseline.ps1.
    $s = ($m -replace '\s+', ' ').Trim()
    $s = $s -replace '\b\d+(\.\d+)? ?(ms|s)\b', '<t>'
    $s = $s -replace '[A-Za-z]:\\[^ |]*', '<path>'
    $s = $s -replace '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}', '<guid>'
    if ($s.Length -gt 200) { $s = $s.Substring(0, 200) }
    return $s
}
function Read-Trx([string]$path, [bool]$strict) {
    [xml]$doc = [System.IO.File]::ReadAllText((Get-FullPath $path), [System.Text.Encoding]::UTF8)
    $map = New-Object System.Collections.Hashtable ([System.StringComparer]::Ordinal)
    foreach ($u in $doc.TestRun.Results.UnitTestResult) {
        $id = [string]$u.testName
        if ($map.ContainsKey($id)) { if ($strict) { throw "Duplicate test id in reference run: $id" } else { continue } }
        $msg = ''
        if ($u.Output -and $u.Output.ErrorInfo -and $u.Output.ErrorInfo.Message) { $msg = [string]$u.Output.ErrorInfo.Message }
        elseif ($u.Output -and $u.Output.StdOut) { $msg = [string]$u.Output.StdOut }
        $map[$id] = [pscustomobject]@{ outcome = [string]$u.outcome; signature = (Get-Signature $msg) }
    }
    return $map
}

# Ordered rules: pattern on the full test id -> group, linked issue(s), note. First match wins. A new known failure
# needs a rule here (unclassified entries are refused) and an open SAM-BIM issue.
# Pin notes: "stale pin" = the test pins an earlier count or face number and the 2026-12-13 Q4 validation found the
# current value plausible or needing owner judgement; re-pinning it is the owner's decision under #92.
$rules = @(
    @{ p = 'NineSpaceWallCaptureIntegrationTests\.AcceptanceChain_RigidMotion'; g = 'managed'; s = '93'; i = 'SAM-BIM/SAM_OCCT#93'; n = 'Rigid motion changes the managed nine-space result (Clean3D ties and list order decide).' }
    @{ p = 'MotionInvarianceIntegrationTests\.Solve3D_MachineLocalModel'; g = 'not-run'; s = ''; i = 'n/a (machine-local model)'; n = 'Needs SAM_OCCT_MOTION_PRIVATE_FIXTURE (a machine-local model); never runs in CI.' }
    @{ p = 'MotionInvarianceIntegrationTests\.Solve3D_RigidMotion.*route: "managed"'; g = 'managed'; s = '93'; i = 'SAM-BIM/SAM_OCCT#93'; n = 'Rigid motion changes the forced-managed result (Clean3D ties and list order decide).' }
    @{ p = 'MotionInvarianceIntegrationTests\.Solve3D_RigidMotion'; g = 'raw'; s = '93'; i = 'SAM-BIM/SAM_OCCT#93'; n = 'Rigid motion changes the default-route result.' }
    @{ p = 'GoldenMasterIntegrationTests\.Solve3D_ManagedPath'; g = 'managed'; s = '92,93'; i = 'SAM-BIM/SAM_OCCT#93, SAM-BIM/SAM_OCCT#92'; n = 'Managed golden-master pin differs from the current result; stale pin awaiting owner judgement (#92), managed conditioning (#93).' }
    @{ p = 'Extend3DPlaneTargetIntegrationTests\.'; g = 'managed'; s = '96,92'; i = 'SAM-BIM/SAM_OCCT#96, SAM-BIM/SAM_OCCT#92'; n = 'Managed Extend3D plane-target pin differs; stale pin awaiting owner judgement (#92).' }
    @{ p = 'Extend3DRegressionIntegrationTests\.'; g = 'managed'; s = '96'; i = 'SAM-BIM/SAM_OCCT#96'; n = 'PR49 Extend3D regression (walls/cells).' }
    @{ p = 'PostMergeGuardIntegrationTests\.'; g = 'raw'; s = '92'; i = 'SAM-BIM/SAM_OCCT#92'; n = 'Post-merge guard fixture pin differs; owner judgement on the expected outcome.' }
    @{ p = 'CreateSpacesIntegrationTests\.Spaces_TwoLevelTiltedRawPath'; g = 'raw'; s = '92'; i = 'SAM-BIM/SAM_OCCT#92'; n = 'Stale pin: raw two-level-tilted has 44 rooms, the test pins 43.' }
    @{ p = 'WorkflowParityIntegrationTests\.'; g = 'raw'; s = '92'; i = 'SAM-BIM/SAM_OCCT#92'; n = 'Workflow parity record carries an earlier expectation; owner judgement on the expected outcome.' }
    @{ p = 'PR61Face3DHomeParityTests\.'; g = 'raw'; s = '92'; i = 'SAM-BIM/SAM_OCCT#92'; n = 'Stale pin: Face3D-home parity record expects 19, observes 20.' }
    @{ p = 'LargePanelSewGuardIntegrationTests\.'; g = 'not-run'; s = ''; i = 'n/a (machine-local fixture)'; n = 'Needs SAM_OCCT_LARGE_PANEL_FIXTURE (machine-local fixture); never runs in CI.' }
    @{ p = 'NativeMissingIntegrationTests\.'; g = 'not-run'; s = ''; i = 'n/a (by design)'; n = 'Inverse-gated: runs only when native is ABSENT (by design).' }
)

$ref = Read-Trx $Reference $true
$hist = @()
for ($k = 0; $k -lt $History.Count; $k++) { $lab = Split-Path -Leaf $History[$k]; if ($k -lt $HistoryLabels.Count -and $HistoryLabels[$k]) { $lab = $HistoryLabels[$k] }; $hist += , @($lab, (Read-Trx $History[$k] $false)) }
$refLab = Split-Path -Leaf $Reference; if ($ReferenceLabel) { $refLab = $ReferenceLabel }
$hist += , @($refLab, $ref)

$entries = New-Object System.Collections.ArrayList
$unclassified = 0
foreach ($id in ($ref.Keys | Sort-Object)) {
    $r = $ref[$id]
    if ($r.outcome -eq 'Passed') { continue }
    $rule = $null
    foreach ($x in $rules) { if ($id -match $x.p) { $rule = $x; break } }
    if ($null -eq $rule) { $rule = @{ g = 'unclassified'; s = ''; n = 'NO RULE - classify before committing.' }; $unclassified++ }
    $trail = @(); $first = ''
    foreach ($pair in $hist) {
        $o = 'absent'; if ($pair[1].ContainsKey($id)) { $o = $pair[1][$id].outcome }
        $trail += "$($pair[0])=$o"
        if ($first -eq '' -and $o -ne 'absent' -and $o -ne 'Passed') { $first = $pair[0] }
    }
    $expected = 'Failed'; if ($r.outcome -eq 'NotExecuted') { $expected = 'NotExecuted' }
    [void]$entries.Add([ordered]@{
        id = $id; expected = $expected; group = $rule.g
        issue = [string]$rule.i    # CI runs the comparator with -RequireIssue
        note = $rule.n; firstSeen = $first
        signature = $r.signature; history = ($trail -join '; ')
    })
}

$doc = [ordered]@{
    schema = 'sam-occt-native-baseline/2'
    updated = $Updated
    reference = [ordered]@{
        description = $Description; trx = $refLab; configuration = $Configuration
        samOcctSha = $SamOcctSha; samSha = $SamSha; samSolverSha = $SamSolverSha; nativeSha256 = $NativeSha256
        total = $ref.Count
    }
    groups = @(
        [ordered]@{ id = 'kernel'; title = 'Native kernel only (build, sew, boolean, offset, distance, section)' }
        [ordered]@{ id = 'managed'; title = 'Managed conditioning (Clean3D / Extend3D / managed Solve3D)' }
        [ordered]@{ id = 'raw'; title = 'Raw-route integration and parity' }
        [ordered]@{ id = 'not-run'; title = 'Not executed by design / machine-local fixture' }
    )
    # Reporting aid for tests NOT in the baseline (new failures / skips): first match on "Class.Method" wins.
    classGroups = @(
        [ordered]@{ pattern = '^GoldenMasterIntegrationTests\.Solve3D_RawPath'; group = 'raw' }
        [ordered]@{ pattern = '^(Shells|ShellSection|SewIntegration|SewV2|SewGuardInvalidCell|LargePanelSewGuard|Glue|OcctTopology|TopologyChaining|ExportImport|HistoryExport|Validate|OcctFixture|ExtrudeFace3Ds|TriangulateSurface|ResolvedCellComplex|CellComplexHandoff|NativeMissing|Determinism|PerformanceGuard)'; group = 'kernel' }
        [ordered]@{ pattern = '^(CreateSpaces|WorkflowParity|PR61|RawGate|TiltedSolve|FlatSolve|SourceMap|StackedSlab|CellClassification|GapFill|AperturePreservation|GHParity|HouseAirAndAttic|HouseUnderSplit|Solve3DReport|StageReport|SolverCell|Panel3DSolver|AdjacencyCluster|MergeCoplanar|ExecuteReset|PostMergeGuard|North0|BendVeto|DroppedRetain|DiagnosticsDetail|GateHardening|AvoidInternalShapes)'; group = 'raw' }
        [ordered]@{ pattern = '.'; group = 'managed' }
    )
    entries = $entries
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Get-FullPath $Out), ($doc | ConvertTo-Json -Depth 6), $utf8)
[System.IO.File]::WriteAllText((Get-FullPath $InventoryOut), ((($ref.Keys | Sort-Object) -join "`n") + "`n"), $utf8)
Write-Host "Wrote $($entries.Count) entries to $Out and $($ref.Count) ids to $InventoryOut."
foreach ($g in 'kernel', 'managed', 'raw', 'not-run', 'unclassified') { Write-Host ("  {0,-12} {1}" -f $g, @($entries | Where-Object { $_.group -eq $g }).Count) }
if ($unclassified -gt 0) { Write-Host "::error::$unclassified unclassified entries"; exit 1 }
