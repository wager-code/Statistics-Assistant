param([switch]$CloseInput)
$ErrorActionPreference='Stop'
$controlRoot=Split-Path -Parent $PSScriptRoot
$controlHost=Join-Path $controlRoot 'artifacts/NativeConfiguredGroupMonitor-v08/NativeIdentityProbe.exe'
$controlCandidates=@(Get-Process Weixin | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -eq 1})
if($controlCandidates.Count -ne 1){throw 'Need unique Weixin main process.'}
$controlStart=[Diagnostics.ProcessStartInfo]::new($controlHost)
$controlStart.UseShellExecute=$false;$controlStart.CreateNoWindow=$true
$controlStart.RedirectStandardInput=$true;$controlStart.RedirectStandardOutput=$true;$controlStart.RedirectStandardError=$true
foreach($controlArg in @('--pid',[string]$controlCandidates[0].Id,'--monitor-configured-groups')){$controlStart.ArgumentList.Add($controlArg)}
$controlSession=[Guid]::NewGuid().ToString();$controlSince=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+1
$controlGroup=@{RoomId='10000000000@chatroom';Epoch=1;SinceUnix=$controlSince}
$controlSelection=@{Session=$controlSession;StartedUnix=$controlSince;Revision=1;CaptureBodies=$false;Groups=@($controlGroup)}
$controlLines=[Collections.Generic.List[string]]::new();$controlProcess=[Diagnostics.Process]::Start($controlStart)
function Read-ControlFrame([string]$expected){
 for($controlRead=0;$controlRead -lt 4096;$controlRead++){
  $controlPending=$controlProcess.StandardOutput.ReadLineAsync();if(-not $controlPending.Wait(20000)){throw 'Control frame timeout.'}
  $controlLine=$controlPending.Result;if(-not $controlLine -or $controlLine.Length -gt 8192){throw 'Missing/oversized control frame.'}
  $controlFrame=$controlLine | ConvertFrom-Json
  if($controlFrame.Stage -in @('GroupReceipt','IdentityReceipt')){throw 'Unexpected body frame; do not log it.'}
  if($controlFrame.Stage -notin @('KnownStoppedProbeVerified','GroupMonitorStarted','GroupMonitorUpdated','GroupMetadata','GroupMonitorDiscarded','GroupMonitorCompleted','Failed')){throw 'Unknown control frame.'}
  $controlLines.Add($controlLine)
  if($controlFrame.Stage -eq 'Failed'){throw $controlFrame.Value.Reason}
  if($controlFrame.Stage -eq $expected){return $controlFrame}
 }
 throw 'Too many intermediate metadata frames.'
}
try{
 $controlProcess.StandardInput.WriteLine(($controlSelection | ConvertTo-Json -Depth 6 -Compress));$controlProcess.StandardInput.Flush()
 $controlStarted=Read-ControlFrame 'GroupMonitorStarted'
 if($controlStarted.Value.BodyCaptureEnabled -or $controlStarted.Value.Seconds -ne $null){throw 'Expected metadata-only continuous mode.'}
 $controlSelection.Revision=2;$controlSelection.Groups=@()
 $controlProcess.StandardInput.WriteLine(($controlSelection | ConvertTo-Json -Depth 6 -Compress));$controlProcess.StandardInput.Flush()
 $controlClosed=Read-ControlFrame 'GroupMonitorUpdated';if($controlClosed.Value.Groups -ne 0 -or $controlClosed.Value.Revision -ne 2){throw 'Close acknowledgement mismatch.'}
 $controlSelection.Revision=3;$controlGroup.Epoch=2;$controlGroup.SinceUnix=[Math]::Max($controlSince,[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+1);$controlSelection.Groups=@($controlGroup)
 $controlProcess.StandardInput.WriteLine(($controlSelection | ConvertTo-Json -Depth 6 -Compress));$controlProcess.StandardInput.Flush()
 $controlResumed=Read-ControlFrame 'GroupMonitorUpdated';if($controlResumed.Value.Groups -ne 1 -or $controlResumed.Value.Revision -ne 3){throw 'Resume acknowledgement mismatch.'}
 $controlSelection.Revision=4;$controlSelection.Groups=@()
 $controlProcess.StandardInput.WriteLine(($controlSelection | ConvertTo-Json -Depth 6 -Compress));$controlProcess.StandardInput.Flush()
 $controlClosed=Read-ControlFrame 'GroupMonitorUpdated';if($controlClosed.Value.Groups -ne 0 -or $controlClosed.Value.Revision -ne 4){throw 'Final close acknowledgement mismatch.'}
 if($CloseInput){$controlProcess.StandardInput.Close()}else{$controlProcess.StandardInput.WriteLine('stop');$controlProcess.StandardInput.Flush()}
 $controlEnded=Read-ControlFrame 'GroupMonitorCompleted'
 if(-not $controlProcess.WaitForExit(20000) -or $controlProcess.ExitCode -ne 0 -or -not $controlEnded.Value.EntryRestored -or -not $controlEnded.Value.Drained -or $controlEnded.Value.BodyReadAttempts -ne 0){throw 'Control recovery failed.'}
 $controlLog=Join-Path $controlRoot ('artifacts/logs/configured-group-control-'+[Guid]::NewGuid().ToString('N')+'.jsonl')
 $controlLines | Set-Content -LiteralPath $controlLog -Encoding utf8
 [pscustomobject]@{Success=$true;MetadataOnly=$true;Transitions='enabled/closed/resumed-new-epoch/closed';StoppedBy= $(if($CloseInput){'parent-input-EOF'}else{'stop-command'});EntryRestored=$true;Drained=$true;BodyReadAttempts=0;Log=$controlLog} | ConvertTo-Json
}finally{if(-not $controlProcess.HasExited){$controlProcess.Kill();$controlProcess.WaitForExit()};$controlProcess.Dispose()}
