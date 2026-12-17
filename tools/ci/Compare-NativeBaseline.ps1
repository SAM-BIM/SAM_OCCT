<#
  Compare-NativeBaseline.ps1 - SAM-BIM/SAM_OCCT#92 native integration test gate (used by .github/workflows/native-tests.yml)

  Compares .trx files from SAM.OCCT.IntegrationTests with a checked-in known-outcome baseline
  (native-test-baseline.json) and a test inventory (one full test id per line) and fails on drift:

    NEW_FAILURE        Failed/Error/Timeout/Aborted/unknown outcome, test not in the baseline
    UNEXPECTED_PASS    baseline says Failed or NotExecuted, run says Passed   -> remove the entry
    UNEXPECTED_SKIP    NotExecuted, not in the baseline (a native that did not load skips everything)
    OUTCOME_CHANGED    baseline Failed <-> run NotExecuted
    MISSING            baseline entry absent from the run
    MISSING_TEST       inventory id absent from the run (crash / hang / partial TRX / filter / rename)
    DUPLICATE_RESULT   the same test id reported more than once (theory-name collision or shard overlap)
    RUN_ABORTED        TRX run summary or run messages show an aborted run / crashed test host,
                       or dotnet test exit code other than 0 or 1
    BASELINE_INVALID   a known failure with an empty/malformed issue link (with -RequireIssue; an
                       unsubstituted {{X}} placeholder only with -StrictIssues), or a full run without -Inventory
    BASELINE_ADDED     entry present here but not in -BaseBaseline (new known failure in this PR;
                       allowed only with -AllowBaselineAdditions, i.e. an owner-applied label)
  Warnings (reported, not failing unless -StrictMessages):
    MESSAGE_CHANGED    a known failure now fails with a different normalised assertion message
    NEW_TEST           test not in the inventory (add it to the inventory)
    UNRESOLVED_LINK    a baseline issue link is still a {{X}} placeholder (with -RequireIssue)

  Exit: 0 = matches, 1 = drift, 2 = bad input. Windows PowerShell 5.1 and pwsh 7.
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Trx,
    [Parameter(Mandatory = $true)][string]$Baseline,
    [string]$Inventory = '',
    [string]$BaseBaseline = '',
    [switch]$AllowBaselineAdditions,
    [switch]$RequireIssue,
    [switch]$StrictIssues,
    [switch]$StrictMessages,
    [int]$DotnetExitCode = -1,
    [string]$SummaryPath = '',
    [string]$JsonOut = '',
    [string]$NativeHashLine = '',
    # Local filtered runs and the CI smoke step only: no MISSING / MISSING_TEST. Uses -MinResults.
    [switch]$Partial,
    [int]$MinResults = 1
)

$ErrorActionPreference = 'Stop'
# A comma-separated list arrives as one string through "powershell -File"; accept both forms.
if ($Trx.Count -eq 1 -and -not (Test-Path -LiteralPath $Trx[0])) { $Trx = @($Trx[0] -split ',' | Where-Object { $_ }) }
function Get-FullPath([string]$p) { if (-not $p) { return $p }; return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($p) }
function Read-Utf8([string]$path) { return [System.IO.File]::ReadAllText((Get-FullPath $path), [System.Text.Encoding]::UTF8) }
function New-OrdinalMap { return New-Object System.Collections.Hashtable ([System.StringComparer]::Ordinal) }
function Get-ClassName([string]$testName) { return ((($testName -replace '\(.*$', '') -replace '\.[^.]+$', '') -replace '^SAM\.OCCT\.IntegrationTests\.', '') }
function Get-Signature([string]$m) {
    # Normalised assertion message: whitespace collapsed, run-dependent noise (timings, paths, guids) removed.
    $s = ($m -replace '\s+', ' ').Trim()
    $s = $s -replace '\b\d+(\.\d+)? ?(ms|s)\b', '<t>'
    $s = $s -replace '[A-Za-z]:\\[^ |]*', '<path>'
    $s = $s -replace '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}', '<guid>'
    if ($s.Length -gt 200) { $s = $s.Substring(0, 200) }
    return $s
}
function Format-Cell([string]$s) {
    if ($null -eq $s) { return '' }
    $s = ($s -replace '[\r\n]+', ' ') -replace '\|', '\|'
    $s = $s -replace '&', '&amp;' -replace '<', '&lt;' -replace '>', '&gt;' -replace '`', "'"
    return $s
}
function Format-Annotation([string]$s) { return ($s -replace '%', '%25' -replace "`r", '%0D' -replace "`n", '%0A') }

$failLike = @('Failed', 'Error', 'Timeout', 'Aborted')
$rank = @{ 'Passed' = 0; 'NotExecuted' = 1 }

# ---- baseline --------------------------------------------------------------------
try { $bl = (Read-Utf8 $Baseline) | ConvertFrom-Json } catch { Write-Host "::error::Cannot read baseline '$Baseline': $_"; exit 2 }
if ($bl.schema -ne 'sam-occt-native-baseline/2') { Write-Host "::error::Unsupported baseline schema '$($bl.schema)'"; exit 2 }
$known = New-OrdinalMap
foreach ($e in $bl.entries) {
    if ($known.ContainsKey($e.id)) { Write-Host "::error::Duplicate baseline id: $($e.id)"; exit 2 }
    $known[$e.id] = $e
}
function Get-DriftGroup([string]$testName) {
    $cm = (($testName -replace '\(.*$', '') -replace '^SAM\.OCCT\.IntegrationTests\.', '')
    if ($bl.classGroups) { foreach ($cg in $bl.classGroups) { if ($cm -match $cg.pattern) { return "$($cg.group) ($(Get-ClassName $testName))" } } }
    return "unmapped ($(Get-ClassName $testName))"
}

$drift = New-Object System.Collections.ArrayList
$warn = New-Object System.Collections.ArrayList
function Add-Drift($kind, $id, $group, $issue, $outcome, $expected, $message) {
    [void]$drift.Add([pscustomobject]@{ kind = $kind; id = $id; group = $group; issue = $issue; outcome = $outcome; expected = $expected; message = $message })
}

# ---- runs --------------------------------------------------------------------------
$results = New-OrdinalMap
# 'blame' alone is not an abort: the Blame collector also reports 'All tests finished running' on a clean run.
$abortPattern = '(?i)test run (was )?aborted|test host process crashed|testhost.* exited|active test run was aborted|hang dump|blame-hang|timeout was reached'
foreach ($p in $Trx) {
    try { [xml]$doc = Read-Utf8 $p } catch { Write-Host "::error::Cannot parse TRX '$p': $_"; exit 2 }
    $rs = $doc.TestRun.ResultSummary
    if ($rs -and @('Completed', 'Failed', 'Passed') -notcontains [string]$rs.outcome) {
        Add-Drift 'RUN_ABORTED' "(run $(Split-Path -Leaf $p))" '' '' ([string]$rs.outcome) 'Completed/Failed' 'TRX ResultSummary outcome is not a normal completion.'
    }
    if ($rs -and $rs.RunInfos) {
        foreach ($ri in @($rs.RunInfos.RunInfo)) {
            $t = [string]$ri.Text
            if ($t -match $abortPattern) { Add-Drift 'RUN_ABORTED' "(run $(Split-Path -Leaf $p))" '' '' 'run message' 'none' (($t -replace '\s+', ' ').Trim()) }
        }
    }
    foreach ($u in $doc.TestRun.Results.UnitTestResult) {
        $id = [string]$u.testName; $o = [string]$u.outcome
        $msg = ''
        if ($u.Output -and $u.Output.ErrorInfo -and $u.Output.ErrorInfo.Message) { $msg = [string]$u.Output.ErrorInfo.Message }
        elseif ($u.Output -and $u.Output.StdOut) { $msg = [string]$u.Output.StdOut }
        $r = [pscustomobject]@{ id = $id; outcome = $o; message = (Get-Signature $msg); trx = (Split-Path -Leaf $p) }
        if ($results.ContainsKey($id)) {
            Add-Drift 'DUPLICATE_RESULT' $id (Get-DriftGroup $id) '' "$($results[$id].outcome)+$o" 'one result' 'Same test id reported twice: theory display-name collision or overlapping shards.'
            $pk = 2; if ($rank.ContainsKey($results[$id].outcome)) { $pk = $rank[$results[$id].outcome] }
            $rk = 2; if ($rank.ContainsKey($o)) { $rk = $rank[$o] }
            if ($rk -gt $pk) { $results[$id] = $r }
        } else { $results[$id] = $r }
    }
}
if ($DotnetExitCode -ge 0 -and @(0, 1) -notcontains $DotnetExitCode) {
    Add-Drift 'RUN_ABORTED' '(dotnet test)' '' '' "exit $DotnetExitCode" '0 or 1' 'dotnet test ended abnormally (crash, blame-hang kill, build or discovery error).'
}

# ---- classify ------------------------------------------------------------------------
$knownSeen = New-Object System.Collections.ArrayList
$counts = @{ Passed = 0; Failed = 0; NotExecuted = 0 }
foreach ($r in $results.Values) {
    $o = $r.outcome
    $isFail = ($failLike -contains $o) -or (@('Passed', 'NotExecuted') -notcontains $o)
    if ($o -eq 'Passed') { $counts.Passed++ } elseif ($o -eq 'NotExecuted') { $counts.NotExecuted++ } else { $counts.Failed++ }
    if ($known.ContainsKey($r.id)) {
        $e = $known[$r.id]; $exp = [string]$e.expected
        if ($o -eq 'Passed') {
            Add-Drift 'UNEXPECTED_PASS' $r.id $e.group $e.issue $o $exp 'Known defect now passes: remove its entry in this PR and update the linked issue.'
        } elseif (($exp -eq 'Failed' -and $isFail) -or ($exp -eq 'NotExecuted' -and $o -eq 'NotExecuted')) {
            [void]$knownSeen.Add([pscustomobject]@{ id = $r.id; group = $e.group; issue = $e.issue; outcome = $o })
            if ($exp -eq 'Failed' -and $e.signature -and $r.message -ne [string]$e.signature) {
                [void]$warn.Add([pscustomobject]@{ kind = 'MESSAGE_CHANGED'; id = $r.id; group = $e.group; detail = "was: $($e.signature) / now: $($r.message)" })
            }
        } else {
            Add-Drift 'OUTCOME_CHANGED' $r.id $e.group $e.issue $o $exp $r.message
        }
    } elseif ($isFail) {
        Add-Drift 'NEW_FAILURE' $r.id (Get-DriftGroup $r.id) '' $o 'Passed' $r.message
    } elseif ($o -eq 'NotExecuted') {
        Add-Drift 'UNEXPECTED_SKIP' $r.id (Get-DriftGroup $r.id) '' $o 'Passed' $r.message
    }
}

if ($Partial) {
    if ($results.Count -lt $MinResults) { Add-Drift 'MISSING_TEST' '(partial run)' '' '' "$($results.Count) results" ">= $MinResults" 'Filtered run matched too few tests.' }
} else {
    foreach ($id in $known.Keys) {
        if (-not $results.ContainsKey($id)) { $e = $known[$id]; Add-Drift 'MISSING' $id $e.group $e.issue 'absent' $e.expected 'Baseline test not in the run: crash, rename or deletion.' }
    }
    if ($Inventory) {
        $inv = New-OrdinalMap
        foreach ($line in ((Read-Utf8 $Inventory) -split "`r?`n")) { if ($line.Trim()) { $inv[$line.Trim()] = $true } }
        foreach ($id in $inv.Keys) { if (-not $results.ContainsKey($id) -and -not $known.ContainsKey($id)) { Add-Drift 'MISSING_TEST' $id (Get-DriftGroup $id) '' 'absent' 'present' 'Inventory test not in the run: crash, hang, filter or rename.' } }
        foreach ($id in $results.Keys) { if (-not $inv.ContainsKey($id)) { [void]$warn.Add([pscustomobject]@{ kind = 'NEW_TEST'; id = $id; group = (Get-DriftGroup $id); detail = 'Not in the inventory: add it.' }) } }
    } else {
        Add-Drift 'BASELINE_INVALID' '(inventory)' '' '' 'none' 'inventory file' 'A full run needs -Inventory so missing tests are detected exactly.'
    }
}

if ($RequireIssue) {
    # Failed entries need an issue link. An unsubstituted {{X}} placeholder is only a WARNING
    # (UNRESOLVED_LINK) so a not-yet-substituted baseline never turns every run red; it becomes
    # drift with -StrictIssues. An empty or malformed link is drift. NotExecuted entries may say
    # "n/a (...)" because they are by design, not defects.
    foreach ($e in $bl.entries) {
        $iss = [string]$e.issue
        if ($e.expected -eq 'NotExecuted' -and $iss -match '^n/a') { continue }
        if ($iss -match '\{\{[A-Z][A-Za-z-]*\}\}') {
            if ($StrictIssues) { Add-Drift 'BASELINE_INVALID' $e.id $e.group $iss 'placeholder' 'SAM-BIM/<repo>#n' 'Unresolved issue placeholder.' }
            else { [void]$warn.Add([pscustomobject]@{ kind = 'UNRESOLVED_LINK'; id = $e.id; group = $e.group; detail = "issue link not substituted yet: $iss" }) }
        } elseif ($iss -notmatch '#\d+') {
            Add-Drift 'BASELINE_INVALID' $e.id $e.group $iss 'no issue link' 'SAM-BIM/<repo>#n' 'Every known failure needs a linked defect issue.'
        }
    }
}
if ($BaseBaseline) {
    try { $base = (Read-Utf8 $BaseBaseline) | ConvertFrom-Json } catch { Write-Host "::error::Cannot read base baseline: $_"; exit 2 }
    $baseIds = New-OrdinalMap; foreach ($e in $base.entries) { $baseIds[$e.id] = $true }
    foreach ($e in $bl.entries) { if (-not $baseIds.ContainsKey($e.id) -and -not $AllowBaselineAdditions) { Add-Drift 'BASELINE_ADDED' $e.id $e.group $e.issue 'added' 'owner-approved label' 'New known-failure entry added in this PR without owner approval.' } }
}
if ($StrictMessages) { foreach ($w in @($warn | Where-Object { $_.kind -eq 'MESSAGE_CHANGED' })) { Add-Drift 'MESSAGE_CHANGED' $w.id $w.group '' 'Failed' 'same failure' $w.detail } }

# ---- report ----------------------------------------------------------------------------
$sb = New-Object System.Text.StringBuilder
$status = 'MATCHES BASELINE'; if ($drift.Count -gt 0) { $status = "DRIFT ($($drift.Count))" }
[void]$sb.AppendLine("## SAM_OCCT native integration tests - $status")
[void]$sb.AppendLine('')
[void]$sb.AppendLine("Run: $($results.Count) tests - $($counts.Passed) passed, $($counts.Failed) failed, $($counts.NotExecuted) not executed. Baseline: $($known.Count) entries ($(Format-Cell (Split-Path -Leaf $Baseline)), updated $($bl.updated), reference: $(Format-Cell $bl.reference.description)).")
if ($NativeHashLine) { [void]$sb.AppendLine(''); [void]$sb.AppendLine("Runtime: $(Format-Cell $NativeHashLine)") }
[void]$sb.AppendLine('')
if ($drift.Count -gt 0) {
    [void]$sb.AppendLine('### Drift (fails the job)')
    [void]$sb.AppendLine('| Kind | Group / class | Test | Outcome | Expected | Detail |')
    [void]$sb.AppendLine('|---|---|---|---|---|---|')
    foreach ($d in ($drift | Sort-Object kind, group, id)) { [void]$sb.AppendLine("| $($d.kind) | $(Format-Cell $d.group) | $(Format-Cell $d.id) | $(Format-Cell $d.outcome) | $(Format-Cell $d.expected) | $(Format-Cell $d.message) |") }
    [void]$sb.AppendLine('')
}
if ($warn.Count -gt 0) {
    [void]$sb.AppendLine('### Warnings')
    foreach ($w in ($warn | Sort-Object kind, id)) { [void]$sb.AppendLine("- $($w.kind) [$(Format-Cell $w.group)] $(Format-Cell $w.id): $(Format-Cell $w.detail)") }
    [void]$sb.AppendLine('')
}
[void]$sb.AppendLine('### Known baseline outcomes by group')
[void]$sb.AppendLine('| Group | Known (still failing / not run) | Drift in group |')
[void]$sb.AppendLine('|---|---|---|')
foreach ($g in $bl.groups) {
    $k = @($knownSeen | Where-Object { $_.group -eq $g.id }).Count
    $dd = @($drift | Where-Object { $_.group -eq $g.id -or ([string]$_.group).StartsWith("$($g.id) (") }).Count
    [void]$sb.AppendLine("| $(Format-Cell $g.title) | $k | $dd |")
}
[void]$sb.AppendLine('')
[void]$sb.AppendLine('<details><summary>Known entries seen in this run</summary>')
[void]$sb.AppendLine('')
foreach ($k in ($knownSeen | Sort-Object group, id)) { [void]$sb.AppendLine("- [$($k.group)] $($k.outcome) $(Format-Cell $k.id) $(Format-Cell $k.issue)") }
[void]$sb.AppendLine('</details>')

$md = $sb.ToString()
Write-Host $md
$utf8 = New-Object System.Text.UTF8Encoding($false)
if ($SummaryPath) { [System.IO.File]::AppendAllText((Get-FullPath $SummaryPath), $md, $utf8) }
if ($JsonOut) { [System.IO.File]::WriteAllText((Get-FullPath $JsonOut), ([pscustomobject]@{ status = $status; counts = $counts; drift = $drift; warnings = $warn; known = $knownSeen } | ConvertTo-Json -Depth 6), $utf8) }
foreach ($d in $drift) { Write-Host ("::error title=Native baseline {0}::{1}" -f $d.kind, (Format-Annotation "$($d.id) ($($d.outcome), expected $($d.expected))")) }
foreach ($w in $warn) { Write-Host ("::warning title=Native baseline {0}::{1}" -f $w.kind, (Format-Annotation $w.id)) }
if ($drift.Count -gt 0) { exit 1 }
exit 0
