param([switch]$Pipeline)
$ErrorActionPreference='Stop';$parserRoot=Split-Path -Parent $PSScriptRoot
if($Pipeline){throw 'The old unscoped pipeline mode is retired. Use GroupDirectoryRunner.ReadKnownNamesAsync with the known-group allowlist; never log its raw frames.'}
$parserClient=@(Get-Process Weixin | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -eq 1})
if($parserClient.Count -ne 1){throw 'Need a unique Weixin main process.'}
$parserDirectory=Join-Path $parserRoot $(if($Pipeline){'artifacts/NativeGroupPipelineHost'}else{'artifacts/NativeGroupNameParserHost'})
if(-not(Test-Path -LiteralPath $parserDirectory -PathType Container)){throw 'Build the metadata host into its reusable directory first.'}
$parserHost=if($Pipeline){'artifacts/NativeGroupPipelineHost/NativeTargetPreview.exe'}else{'artifacts/NativeGroupNameParserHost/NativeTargetPreview.exe'}
$parserStart=[Diagnostics.ProcessStartInfo]::new((Join-Path $parserRoot $parserHost))
$parserStart.UseShellExecute=$false;$parserStart.CreateNoWindow=$true;$parserStart.RedirectStandardInput=$true;$parserStart.RedirectStandardOutput=$true;$parserStart.RedirectStandardError=$true
foreach($parserArg in @($(if($Pipeline){'--discover-group-names-pipeline'}else{'--discover-group-names-parser'}),[string]$parserClient[0].Id,'--agree-group-metadata-only')){$parserStart.ArgumentList.Add($parserArg)}
$parserProcess=[Diagnostics.Process]::Start($parserStart);$parserGroups=[Collections.Generic.List[object]]::new();$parserEvents=[Collections.Generic.List[string]]::new();$parserClock=[Diagnostics.Stopwatch]::StartNew();$parserSummary=$null;$parserPending=$null
try{
 while($parserClock.Elapsed.TotalSeconds -lt 110){
  if($null -eq $parserPending){$parserPending=$parserProcess.StandardOutput.ReadLineAsync()};if(-not $parserPending.Wait(1000)){continue}
  $parserLine=$parserPending.Result;$parserPending=$null;if(-not $parserLine){break};if($parserLine.Length -gt 8192){throw 'Group metadata frame too large.'}
  $parserFrame=$parserLine | ConvertFrom-Json
  if($parserFrame.Kind -eq 'Group'){$parserGroups.Add($parserFrame.Value)}else{$parserEvents.Add($parserLine);if($parserFrame.Kind -eq 'GroupStarted'){[pscustomobject]@{Started=$true;Seconds=90;OnlyGroupIdsAndNames=$true;Directory=$parserDirectory} | ConvertTo-Json -Compress};if($parserFrame.Kind -eq 'GroupFailed'){throw $parserFrame.Value.Reason};if($parserFrame.Kind -eq 'GroupCompleted'){$parserSummary=$parserFrame.Value}}
 }
 if(-not $parserProcess.WaitForExit(10000) -or $parserProcess.ExitCode -ne 0 -or -not $parserSummary.EntryRestored -or -not $parserSummary.Drained){throw 'Group metadata recovery not confirmed.'}
 $parserEvents | Set-Content -LiteralPath (Join-Path $parserDirectory 'metadata-events.jsonl') -Encoding utf8
 [pscustomobject]@{ClientPid=$parserClient[0].Id;ClientStartTicks=$parserClient[0].StartTime.ToUniversalTime().Ticks;At=[DateTimeOffset]::Now;Source=$(if($Pipeline){'ContactMetadataPipeline'}else{'ContactCacheInsertion'});CompleteListVerified=$false;Groups=@($parserGroups.ToArray())} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $parserDirectory 'groups.json') -Encoding utf8
 [pscustomobject]@{Completed=$true;FromCache=[bool]$parserSummary.FromCache;Calls=$parserSummary.Calls;Records=$parserSummary.Records;Groups=$parserSummary.Groups;Names=@($parserGroups | Where-Object {-not [string]::IsNullOrWhiteSpace($_.Name)}).Count;EntryRestored=$parserSummary.EntryRestored;Drained=$parserSummary.Drained;MessageBodiesRead=$false;DatabaseQueriesIssued=$false;Directory=$parserDirectory} | ConvertTo-Json
}finally{if(-not $parserProcess.HasExited){$parserProcess.StandardInput.WriteLine('stop');$parserProcess.StandardInput.Flush();if(-not $parserProcess.WaitForExit(10000)){$parserProcess.Kill();$parserProcess.WaitForExit()}};$parserProcess.Dispose()}
