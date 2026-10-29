param([Parameter(Mandatory=$true)][string]$ReportPath, [string]$ExpectedVersion = '4.1.2.17')
$ErrorActionPreference = 'Stop'
# Analyze existing structured evidence only. Never loads any DLL or starts a process.
$rows = @([IO.File]::ReadAllLines([IO.Path]::GetFullPath($ReportPath)) | ForEach-Object { ConvertFrom-Json -InputObject $_ })
$completed = @($rows | Where-Object Stage -EQ 'Completed')
$last = if ($completed.Count -gt 0) { $completed[-1].Detail } else { $null }
$callCompleted = ($null -ne $last -and $last.Mode -eq 'IsolatedX86SdkVersionQuery' -and
    $last.LoaderLoaded -eq $true -and $last.CandidateExecutable -eq $true -and
    $last.VersionCallStarted -eq $true -and $last.VersionCallReturned -eq $true -and
    $last.LoaderUnloaded -eq $true -and $null -eq $last.ErrorCode)
$reportedVersion = if ($callCompleted) { $last.SdkReportedInstalledVersion } else { $null }
$matches = ($callCompleted -and $reportedVersion -eq $ExpectedVersion)
[pscustomobject]@{
    QueryAndReleaseCallsCompleted = $callCompleted
    SdkReportedVersion = $reportedVersion
    ExpectedClientVersion = $ExpectedVersion
    VersionMatchesExpected = $matches
    Outcome = $(if (-not $callCompleted) { 'IncompleteOrFailed' } elseif ($matches) { 'VersionQueryCompleted_NotHookProof' } else { 'VersionQueryCompleted_VersionMismatch' })
    ReadyForMessageInjection = $false
    RealMessageReceptionVerified = $false
} | ConvertTo-Json
