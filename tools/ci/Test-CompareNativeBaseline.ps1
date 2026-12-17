<#
  Test-CompareNativeBaseline.ps1 - self-test of Compare-NativeBaseline.ps1 (SAM-BIM/SAM_OCCT#92).

  Builds small synthetic TRX files, a synthetic baseline and an inventory in a temporary folder and checks that the
  comparator passes the matching run and fails (or warns) on every kind of drift it exists to catch. Run by
  native-tests.yml before the native suite; runs in seconds and needs no native library.

  Exit 0 when every case behaves as expected, 1 otherwise. Windows PowerShell 5.1 and pwsh 7.
#>
$ErrorActionPreference = 'Stop'
$compare = Join-Path $PSScriptRoot 'Compare-NativeBaseline.ps1'
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('native-baseline-selftest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$psExe = (Get-Process -Id $PID).Path

$ns = 'SAM.OCCT.IntegrationTests.'
$tests = @('KernelTests.A', 'KernelTests.B', 'ManagedTests.C', 'ManagedTests.Known', 'RawTests.Known', 'NativeMissingIntegrationTests.Inverse')

function New-Trx([string]$name, [hashtable]$outcomes, [hashtable]$messages, [string]$summary = 'Completed', [string]$runInfo = '') {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
    [void]$sb.AppendLine('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>')
    foreach ($k in $outcomes.Keys) {
        $msg = ''
        if ($messages.ContainsKey($k)) { $msg = "<Output><ErrorInfo><Message>$([System.Security.SecurityElement]::Escape($messages[$k]))</Message></ErrorInfo></Output>" }
        [void]$sb.AppendLine("<UnitTestResult testName=`"$ns$k`" outcome=`"$($outcomes[$k])`">$msg</UnitTestResult>")
    }
    [void]$sb.AppendLine('</Results>')
    $ri = ''
    if ($runInfo) { $ri = "<RunInfos><RunInfo outcome=`"Error`"><Text>$runInfo</Text></RunInfo></RunInfos>" }
    [void]$sb.AppendLine("<ResultSummary outcome=`"$summary`">$ri</ResultSummary></TestRun>")
    $path = Join-Path $work $name
    [System.IO.File]::WriteAllText($path, $sb.ToString(), $utf8)
    return $path
}

function Get-Reference {
    return @{
        'KernelTests.A' = 'Passed'; 'KernelTests.B' = 'Passed'; 'ManagedTests.C' = 'Passed'
        'ManagedTests.Known' = 'Failed'; 'RawTests.Known' = 'Failed'; 'NativeMissingIntegrationTests.Inverse' = 'NotExecuted'
    }
}
$refMessages = @{ 'ManagedTests.Known' = 'Assert.Equal() Failure: 9 vs 8 rooms'; 'RawTests.Known' = 'raw route lost a room' }

$baseline = [ordered]@{
    schema = 'sam-occt-native-baseline/2'; updated = '2026-12-17'
    reference = [ordered]@{ description = 'synthetic self-test' }
    groups = @([ordered]@{ id = 'managed'; title = 'Managed' }, [ordered]@{ id = 'raw'; title = 'Raw' }, [ordered]@{ id = 'not-run'; title = 'Not run' })
    classGroups = @([ordered]@{ pattern = '^Kernel'; group = 'kernel' }, [ordered]@{ pattern = '.'; group = 'managed' })
    entries = @(
        [ordered]@{ id = "${ns}ManagedTests.Known"; expected = 'Failed'; group = 'managed'; issue = 'SAM-BIM/SAM_OCCT#93'; signature = 'Assert.Equal() Failure: 9 vs 8 rooms' }
        [ordered]@{ id = "${ns}RawTests.Known"; expected = 'Failed'; group = 'raw'; issue = 'SAM-BIM/SAM_OCCT#93'; signature = 'raw route lost a room' }
        [ordered]@{ id = "${ns}NativeMissingIntegrationTests.Inverse"; expected = 'NotExecuted'; group = 'not-run'; issue = 'n/a (by design)'; signature = '' }
    )
}
$baselinePath = Join-Path $work 'baseline.json'
[System.IO.File]::WriteAllText($baselinePath, ($baseline | ConvertTo-Json -Depth 6), $utf8)
$placeholder = $baseline | ConvertTo-Json -Depth 6 | ConvertFrom-Json
$placeholder.entries[0].issue = '{{A}}'
$placeholderPath = Join-Path $work 'baseline-placeholder.json'
[System.IO.File]::WriteAllText($placeholderPath, ($placeholder | ConvertTo-Json -Depth 6), $utf8)
$nolink = $baseline | ConvertTo-Json -Depth 6 | ConvertFrom-Json
$nolink.entries[0].issue = ''
$nolinkPath = Join-Path $work 'baseline-nolink.json'
[System.IO.File]::WriteAllText($nolinkPath, ($nolink | ConvertTo-Json -Depth 6), $utf8)
$base = $baseline | ConvertTo-Json -Depth 6 | ConvertFrom-Json
$base.entries = @($base.entries | Where-Object { $_.id -ne "${ns}RawTests.Known" })
$basePath = Join-Path $work 'base-baseline.json'
[System.IO.File]::WriteAllText($basePath, ($base | ConvertTo-Json -Depth 6), $utf8)
$inventory = Join-Path $work 'inventory.txt'
[System.IO.File]::WriteAllText($inventory, ((($tests | ForEach-Object { "$ns$_" }) -join "`n") + "`n"), $utf8)

$cases = New-Object System.Collections.ArrayList
function Add-Case([string]$name, [string[]]$trx, [int]$expectedExit, [string]$expectKind, [string[]]$extra = @(), [string]$baselineFile = $baselinePath) {
    [void]$cases.Add([pscustomobject]@{ name = $name; trx = $trx; exit = $expectedExit; kind = $expectKind; extra = $extra; baseline = $baselineFile })
}

$o = Get-Reference
Add-Case 'matching run' @((New-Trx 'match.trx' $o $refMessages)) 0 ''
Add-Case 'matching run, -RequireIssue' @((New-Trx 'match2.trx' $o $refMessages)) 0 '' @('-RequireIssue')

$o = Get-Reference; $o['KernelTests.B'] = 'Failed'
Add-Case 'new failure' @((New-Trx 'newfail.trx' $o $refMessages)) 1 'NEW_FAILURE'

$o = Get-Reference; $o['ManagedTests.Known'] = 'Passed'
Add-Case 'known defect fixed' @((New-Trx 'unexpectedpass.trx' $o $refMessages)) 1 'UNEXPECTED_PASS'

$o = Get-Reference; foreach ($k in @('KernelTests.A', 'KernelTests.B', 'ManagedTests.C', 'ManagedTests.Known', 'RawTests.Known')) { $o[$k] = 'NotExecuted' }; $o['NativeMissingIntegrationTests.Inverse'] = 'Passed'
Add-Case 'native not loaded (everything skips)' @((New-Trx 'notloaded.trx' $o @{})) 1 'UNEXPECTED_SKIP'

$o = Get-Reference; $o.Remove('KernelTests.B')
Add-Case 'test missing from the run' @((New-Trx 'missing.trx' $o $refMessages)) 1 'MISSING_TEST'

$o = Get-Reference; $o.Remove('ManagedTests.Known')
Add-Case 'baseline entry missing from the run' @((New-Trx 'missingknown.trx' $o $refMessages)) 1 'MISSING'

$o = Get-Reference
Add-Case 'aborted run (summary)' @((New-Trx 'aborted.trx' $o $refMessages 'Aborted')) 1 'RUN_ABORTED'
Add-Case 'aborted run (test host crashed)' @((New-Trx 'crashed.trx' $o $refMessages 'Failed' 'The active test run was aborted. Reason: Test host process crashed')) 1 'RUN_ABORTED'
Add-Case 'clean run with the Blame collector note' @((New-Trx 'blameok.trx' $o $refMessages 'Failed' "Data collector 'Blame' message: All tests finished running, Sequence file will not be generated.")) 0 ''
Add-Case 'hang dump (Blame)' @((New-Trx 'hang.trx' $o $refMessages 'Failed' 'The specified inactivity time of 30 minutes has elapsed. Collecting hang dumps from testhost')) 1 'RUN_ABORTED'
Add-Case 'dotnet test exit code 3' @((New-Trx 'exit3.trx' $o $refMessages)) 1 'RUN_ABORTED' @('-DotnetExitCode', '3')

$msg2 = @{ 'ManagedTests.Known' = 'Assert.Equal() Failure: 9 vs 7 rooms'; 'RawTests.Known' = 'raw route lost a room' }
Add-Case 'changed failure message warns' @((New-Trx 'msg.trx' $o $msg2)) 0 'MESSAGE_CHANGED'
Add-Case 'changed failure message fails with -StrictMessages' @((New-Trx 'msg2.trx' $o $msg2)) 1 'MESSAGE_CHANGED' @('-StrictMessages')

Add-Case 'placeholder link warns' @((New-Trx 'ph.trx' $o $refMessages)) 0 'UNRESOLVED_LINK' @('-RequireIssue') $placeholderPath
Add-Case 'placeholder link fails with -StrictIssues' @((New-Trx 'ph2.trx' $o $refMessages)) 1 'BASELINE_INVALID' @('-RequireIssue', '-StrictIssues') $placeholderPath
Add-Case 'empty issue link fails' @((New-Trx 'nolink.trx' $o $refMessages)) 1 'BASELINE_INVALID' @('-RequireIssue') $nolinkPath

Add-Case 'baseline entry added without approval' @((New-Trx 'added.trx' $o $refMessages)) 1 'BASELINE_ADDED' @('-BaseBaseline', $basePath)
Add-Case 'baseline entry added with approval' @((New-Trx 'added2.trx' $o $refMessages)) 0 '' @('-BaseBaseline', $basePath, '-AllowBaselineAdditions')

$a = @{}; $b = @{}; $i = 0
foreach ($k in (Get-Reference).Keys) { if ($i % 2 -eq 0) { $a[$k] = (Get-Reference)[$k] } else { $b[$k] = (Get-Reference)[$k] }; $i++ }
Add-Case 'two shards' @((New-Trx 'shardA.trx' $a $refMessages), (New-Trx 'shardB.trx' $b $refMessages)) 0 ''
$b2 = @{} + $b; $first = @($a.Keys)[0]; $b2[$first] = $a[$first]
Add-Case 'overlapping shards' @((New-Trx 'shardA2.trx' $a $refMessages), (New-Trx 'shardB2.trx' $b2 $refMessages)) 1 'DUPLICATE_RESULT'

$o = Get-Reference; $o['KernelTests.New'] = 'Passed'
Add-Case 'new test not in the inventory warns' @((New-Trx 'newtest.trx' $o $refMessages)) 0 'NEW_TEST'

$smoke = @{ 'KernelTests.A' = 'Passed'; 'KernelTests.B' = 'Passed' }
Add-Case 'partial smoke run' @((New-Trx 'smoke.trx' $smoke @{})) 0 '' @('-Partial', '-MinResults', '2')
Add-Case 'partial smoke run, too few results' @((New-Trx 'smoke2.trx' $smoke @{})) 1 'MISSING_TEST' @('-Partial', '-MinResults', '3')
$smokeSkip = @{ 'KernelTests.A' = 'NotExecuted'; 'KernelTests.B' = 'NotExecuted' }
Add-Case 'partial smoke run, native skipped' @((New-Trx 'smoke3.trx' $smokeSkip @{})) 1 'UNEXPECTED_SKIP' @('-Partial', '-MinResults', '2')

$failed = 0
foreach ($c in $cases) {
    $json = Join-Path $work ('out-' + [guid]::NewGuid().ToString('N') + '.json')
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $compare, '-Trx', ($c.trx -join ','), '-Baseline', $c.baseline, '-JsonOut', $json)
    if (-not ($c.extra -contains '-Partial')) { $argList += @('-Inventory', $inventory) }
    $argList += $c.extra
    $null = & $psExe @argList 2>&1
    $exit = $LASTEXITCODE
    $ok = ($exit -eq $c.exit)
    if ($ok -and $c.kind) {
        $r = [System.IO.File]::ReadAllText($json, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        $kinds = @(@($r.drift) | ForEach-Object { $_.kind }) + @(@($r.warnings) | ForEach-Object { $_.kind })
        $ok = $kinds -contains $c.kind
    }
    $mark = 'FAIL'; if ($ok) { $mark = 'ok  ' } else { $failed++ }
    Write-Host ("{0} {1} (exit {2}, expected {3}{4})" -f $mark, $c.name, $exit, $c.exit, $(if ($c.kind) { ", $($c.kind)" } else { '' }))
}
Remove-Item -Recurse -Force $work
if ($failed -gt 0) { Write-Host "::error::Comparator self-test: $failed of $($cases.Count) case(s) failed."; exit 1 }
Write-Host "Comparator self-test: all $($cases.Count) cases behave as expected."
exit 0
