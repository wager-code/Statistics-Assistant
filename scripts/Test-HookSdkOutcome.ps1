$ErrorActionPreference = 'Stop'
$researchRoot = Split-Path -Parent $PSScriptRoot
$testDirectory = Join-Path $researchRoot 'artifacts\HookSdkOutcomeTests'
[void](New-Item -ItemType Directory -Path $testDirectory -Force)
$testCount = 0
foreach ($case in @(
    @{Name='mismatch';Version='2.84.18.17';Returned=$true;Outcome='VersionQueryCompleted_VersionMismatch';Completed=$true},
    @{Name='matching';Version='4.1.2.17';Returned=$true;Outcome='VersionQueryCompleted_NotHookProof';Completed=$true},
    @{Name='call_failed';Version=$null;Returned=$false;Outcome='IncompleteOrFailed';Completed=$false}
)) {
    $fixturePath = Join-Path $testDirectory ($case.Name + '.jsonl')
    $detail = [pscustomobject]@{Mode='IsolatedX86SdkVersionQuery';LoaderLoaded=$true;CandidateExecutable=$true;
        VersionCallStarted=$true;VersionCallReturned=$case.Returned;LoaderUnloaded=$true;ErrorCode=$null;
        SdkReportedInstalledVersion=$case.Version}
    [pscustomobject]@{Stage='Completed';Detail=$detail} | ConvertTo-Json -Compress | Set-Content -LiteralPath $fixturePath -Encoding utf8
    $actual = (& (Join-Path $PSScriptRoot 'Get-HookSdkVersionOutcome.ps1') -ReportPath $fixturePath | Out-String) | ConvertFrom-Json
    if ($actual.Outcome -ne $case.Outcome -or $actual.QueryAndReleaseCallsCompleted -ne $case.Completed -or
        $actual.ReadyForMessageInjection -or $actual.RealMessageReceptionVerified) { throw ('Outcome test failed: ' + $case.Name) }
    $testCount++
}
$partialFixture = Join-Path $testDirectory 'partial.jsonl'
'{"Stage":"VersionQueryStarting"}' | Set-Content -LiteralPath $partialFixture -Encoding utf8
$partial = (& (Join-Path $PSScriptRoot 'Get-HookSdkVersionOutcome.ps1') -ReportPath $partialFixture | Out-String) | ConvertFrom-Json
if ($partial.Outcome -ne 'IncompleteOrFailed' -or $partial.QueryAndReleaseCallsCompleted) { throw 'Partial evidence must not pass.' }
$testCount++
Write-Output ('PASS {0} synthetic outcome checks; no DLL loaded.' -f $testCount)
