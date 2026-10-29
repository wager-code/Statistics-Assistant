param([switch]$SelfCheck, [string]$LoaderPath = 'E:\凤凰工具vx版本\凤凰工具\NoveLoader.dll')
$ErrorActionPreference = 'Stop'
$researchRoot = Split-Path -Parent $PSScriptRoot
$helperDirectory = Join-Path $researchRoot 'artifacts\HookSdkAbiProbe'
$helperPath = Join-Path $helperDirectory 'HookSdkAbiProbe.exe'
if (-not (Test-Path -LiteralPath $helperPath)) { throw 'Publish the win-x86 self-contained HookSdkAbiProbe first.' }
$runId = [Guid]::NewGuid().ToString('N')
$reportPath = Join-Path $helperDirectory ($runId + '.jsonl')
$summaryPath = Join-Path $helperDirectory ($runId + '.summary.json')
$start = [System.Diagnostics.ProcessStartInfo]::new()
$start.FileName = $helperPath
$start.WorkingDirectory = $helperDirectory
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
if ($SelfCheck) { $start.ArgumentList.Add('--self-check') }
else { $start.ArgumentList.Add('--version-only'); $start.ArgumentList.Add([IO.Path]::GetFullPath($LoaderPath)) }
$start.ArgumentList.Add($reportPath)
$child = [System.Diagnostics.Process]::new()
$child.StartInfo = $start
[void]$child.Start()
# Discard vendor console output; retain only our explicitly structured stage report.
$discardOutput = $child.StandardOutput.BaseStream.CopyToAsync([System.IO.Stream]::Null)
$discardError = $child.StandardError.BaseStream.CopyToAsync([System.IO.Stream]::Null)
$finished = $child.WaitForExit(20000)
if (-not $finished) { $child.Kill(); [void]$child.WaitForExit(5000) }
$exitCode = if ($child.HasExited) { $child.ExitCode } else { $null }
$stages = @()
if (Test-Path -LiteralPath $reportPath) {
 foreach ($stageLine in [IO.File]::ReadAllLines($reportPath)) {
  try { $stages += ConvertFrom-Json -InputObject $stageLine } catch { }
 }
}
$outcome = $null
if (-not $SelfCheck -and (Test-Path -LiteralPath $reportPath)) {
 $outcome = (& (Join-Path $PSScriptRoot 'Get-HookSdkVersionOutcome.ps1') -ReportPath $reportPath | Out-String) | ConvertFrom-Json
}
$summary = [pscustomobject]@{
 Mode = $(if ($SelfCheck) { 'SelfCheck' } else { 'ApprovedSdkVersionQuery' })
 ChildProcessId = $child.Id
 TimedOut = (-not $finished)
 ExitCode = $exitCode
 LastStage = $(if ($stages.Count -gt 0) { $stages[-1].Stage } else { 'NoStructuredReport' })
 StageReport = $reportPath
 InjectionApiCalledByProbe = $false
 MessageReceptionVerified = $false
 QueryOutcome = $outcome
}
$summary | ConvertTo-Json | Set-Content -LiteralPath $summaryPath -Encoding utf8
$summary | ConvertTo-Json
$stages | ForEach-Object { $_ | ConvertTo-Json -Depth 4 -Compress }
$child.Dispose()
if (-not $finished -or $exitCode -ne 0) { exit 4 }
if (-not $SelfCheck -and -not $outcome.VersionMatchesExpected) { exit 5 }
exit 0
