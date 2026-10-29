param([switch]$AttachMetadataOnly, [switch]$InitializeOriginalDemoIpc)
$ErrorActionPreference = 'Stop'
if ($InitializeOriginalDemoIpc -and -not $AttachMetadataOnly) { throw 'Original-demo IPC is restricted to the explicit metadata attachment experiment.' }
$researchRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Read-SharedProbeReport.ps1')
. (Join-Path $PSScriptRoot 'Get-ProbeListenerSnapshot.ps1')
$target = $null; $targetListenersBefore = $null; $helperSeenDuring = $false; $helperPresentAfter = $null; $targetStillRunning = $null
if ($AttachMetadataOnly) {
 $targets = @()
 foreach ($client in @(Get-Process Weixin -ErrorAction SilentlyContinue)) {
  foreach ($clientModule in @($client.Modules | Where-Object ModuleName -EQ 'Weixin.dll')) {
   if ($clientModule.FileVersionInfo.FileVersion -ne '4.1.2.17') { continue }
   if ((Get-FileHash -LiteralPath $clientModule.FileName -Algorithm SHA256).Hash -ne '73890EDB8EFACADA743FD8ACCC5D86A64FB9613EBC9CB2289A073AF49755074D') { continue }
   if (@($client.Modules | Where-Object ModuleName -In @('NoveHelper.dll','Helper_4.1.2.17.dll')).Count -gt 0) { throw 'A known Helper module is already present; do not attach twice.' }
   $targets += [pscustomobject]@{ProcessId=$client.Id;StartTicks=$client.StartTime.ToUniversalTime().Ticks;ClientDll=$clientModule.FileName}
  }
 }
 if ($targets.Count -ne 1) { throw 'Exactly one verified target WeChat process is required.' }
 $target = $targets[0]
 $targetListenersBefore = Get-ProbeListenerSnapshot -ProcessId $target.ProcessId
 if (-not $targetListenersBefore.QuerySucceeded) { throw 'Target listener baseline could not be queried.' }
}
$probeDirectory = Join-Path $researchRoot 'artifacts\HookSdkConnectionProbe'
$probeExe = Join-Path $probeDirectory 'HookSdkConnectionProbe.exe'
$runId = [Guid]::NewGuid().ToString('N')
$reportPath = Join-Path $probeDirectory ($runId + '.jsonl')
$stopPath = Join-Path $probeDirectory ($runId + '.stop')
$summaryPath = Join-Path $probeDirectory ($runId + '.summary.json')
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $probeExe; $start.WorkingDirectory = $probeDirectory
$start.UseShellExecute = $false; $start.CreateNoWindow = $true; $start.WindowStyle = 'Hidden'
$start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
$arguments = if ($AttachMetadataOnly) {
 @($(if ($InitializeOriginalDemoIpc) {'--attach-metadata-ipc'} else {'--attach-metadata-only'}),'E:\凤凰工具vx版本\凤凰工具\NoveLoader.dll','E:\凤凰工具vx版本\凤凰工具\NoveHelper.dll',[string]$target.ProcessId,[string]$target.StartTicks,$target.ClientDll,'测试群',$reportPath,$stopPath)
} else { @('--connection-only','E:\凤凰工具vx版本\凤凰工具\NoveLoader.dll',$reportPath,$stopPath) }
foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
$child = [Diagnostics.Process]::new(); $child.StartInfo = $start
[void]$child.Start()
$discardOutput = $child.StandardOutput.BaseStream.CopyToAsync([IO.Stream]::Null)
$discardError = $child.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
$listeners = @(); $listenerInspectionCompleted = $false; $ready = $false
$parentErrorType = $null
$networkGuard = $false; $postAttachObserved = $false; $newExternalListeners = @()
try {
 $deadline = [DateTime]::UtcNow.AddSeconds(6)
 while (-not $child.HasExited -and [DateTime]::UtcNow -lt $deadline) {
  if (Test-Path -LiteralPath $reportPath) {
   if ((Read-SharedProbeReport -Path $reportPath).Contains('AwaitingParentInspection')) { $ready = $true; break }
  }
  Start-Sleep -Milliseconds 100
 }
 if ($ready -and -not $child.HasExited) {
  $snapshot = Get-ProbeListenerSnapshot -ProcessId $child.Id
  $listeners = @($snapshot.Listeners); $listenerInspectionCompleted = $snapshot.QuerySucceeded
  $networkGuard = $snapshot.NoObservedExternalListener
 }
 if ($AttachMetadataOnly -and $ready -and $networkGuard -and -not $child.HasExited) {
  [IO.File]::WriteAllText($stopPath,'allow-attach')
  $attachmentDeadline = [DateTime]::UtcNow.AddSeconds(30)
  while (-not $child.HasExited -and [DateTime]::UtcNow -lt $attachmentDeadline) {
   $liveReport = Read-SharedProbeReport -Path $reportPath
   if (-not $postAttachObserved -and $liveReport.Contains('TargetInjectionReturned')) {
    $postAttachObserved = $true
    $hostSnapshot = Get-ProbeListenerSnapshot -ProcessId $child.Id
    $targetSnapshot = Get-ProbeListenerSnapshot -ProcessId $target.ProcessId
    $beforeKeys = @($targetListenersBefore.Listeners | ForEach-Object { $_.LocalAddress + ':' + $_.LocalPort })
    $newExternalListeners = @($targetSnapshot.Listeners | Where-Object { ($_.LocalAddress + ':' + $_.LocalPort) -notin $beforeKeys -and $_.LocalAddress -notin @('127.0.0.1','::1') })
    if (-not $hostSnapshot.NoObservedExternalListener -or -not $targetSnapshot.QuerySucceeded -or $newExternalListeners.Count -gt 0) {
     $networkGuard = $false; [IO.File]::WriteAllText($stopPath,'stop')
    }
    try { $attachedClient = Get-Process -Id $target.ProcessId -ErrorAction Stop; $helperSeenDuring = @($attachedClient.Modules | Where-Object ModuleName -In @('NoveHelper.dll','Helper_4.1.2.17.dll')).Count -gt 0 } catch { }
   }
   Start-Sleep -Milliseconds 100
  }
 }
} catch { $parentErrorType = $_.Exception.GetType().Name }
finally {
 [IO.File]::WriteAllText($stopPath,'stop')
 $finished = $child.WaitForExit(15000)
 if (-not $finished) { $child.Kill(); [void]$child.WaitForExit(5000) }
}
$stages = @()
if (Test-Path -LiteralPath $reportPath) {
 foreach ($line in [IO.File]::ReadAllLines($reportPath)) { try { $stages += ConvertFrom-Json -InputObject $line } catch {} }
}
$outsideLoopback = @($listeners | Where-Object LocalAddress -NotIn @('127.0.0.1','::1'))
if ($AttachMetadataOnly) {
 try {
  $afterClient = Get-Process -Id $target.ProcessId -ErrorAction Stop
  $targetStillRunning = $afterClient.StartTime.ToUniversalTime().Ticks -eq $target.StartTicks
  $helperPresentAfter = @($afterClient.Modules | Where-Object ModuleName -In @('NoveHelper.dll','Helper_4.1.2.17.dll')).Count -gt 0
 } catch { $targetStillRunning = $false }
}
$injectionAttempted = @($stages | Where-Object Stage -EQ 'TargetInjectionStarting').Count -gt 0
$summary = [pscustomobject]@{Mode=$(if ($AttachMetadataOnly) {'TargetAttachment_MetadataOnly'} else {'ConnectionOnly_CountsOnly'});ChildProcessId=$child.Id;TimedOut=(-not $finished);
 ExitCode=$(if ($child.HasExited) {$child.ExitCode} else {$null});ParentObservedReady=$ready;
 ListenerInspectionCompleted=$listenerInspectionCompleted;Listeners=$listeners;NoObservedExternalListener=($listenerInspectionCompleted -and $outsideLoopback.Count -eq 0);
 HasObservedLoopbackListener=(@($listeners | Where-Object LocalAddress -In @('127.0.0.1','::1')).Count -gt 0);
 ListenerSnapshotIsTransportProof=$false;
 ParentErrorType=$parentErrorType;ReportPath=$reportPath;InjectionApiCalled=$injectionAttempted;OriginalDemoIpcRequested=$InitializeOriginalDemoIpc.IsPresent;MessageTextRead=$false;
 NetworkGuardPassed=$networkGuard;PostAttachObservationCompleted=$postAttachObserved;NewExternalTargetListeners=$newExternalListeners;
 TargetProcessId=$(if ($target) {$target.ProcessId} else {$null});TargetStillRunning=$targetStillRunning;HelperModuleObservedDuring=$helperSeenDuring;KnownHelperModulePresentAfter=$helperPresentAfter}
$summary | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $summaryPath -Encoding utf8
$summary | ConvertTo-Json -Depth 5
$stages | ForEach-Object { $_ | ConvertTo-Json -Depth 4 -Compress }
$child.Dispose()
if (-not $finished -or $summary.ExitCode -ne 0 -or $null -ne $parentErrorType) { exit 4 }
if (-not $networkGuard -or ($AttachMetadataOnly -and ($helperPresentAfter -ne $false -or -not $targetStillRunning))) { exit 5 }
exit 0
