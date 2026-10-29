param([switch]$UiSource,[switch]$SessionSource)
$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $researchRoot ('artifacts\group-directory-live-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
$hostPath=Join-Path $researchRoot 'artifacts\NativeTargetPreview-v07\NativeTargetPreview.exe'
$manifest=[IO.File]::ReadAllText((Join-Path $researchRoot 'src\MessageAssistant.Receiving\PreviewHostManifest.g.cs'))
$expected=[regex]::Match($manifest,'ExeSha256="([A-F0-9]{64})"').Groups[1].Value
$lock=[IO.File]::Open($hostPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
$process=[Diagnostics.Process]::new();$launched=$false
try{
 if($expected.Length -ne 64 -or [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($lock)) -ne $expected){throw 'Owned host fingerprint changed.'}
 $clients=@(Get-Process Weixin -ErrorAction Stop | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -gt 0})
 if($clients.Count -ne 1){throw 'Exactly one known client required.'}
 $start=[Diagnostics.ProcessStartInfo]::new($hostPath);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 $mode=if($SessionSource){'--discover-session-ids'}elseif($UiSource){'--discover-groups-ui'}else{'--discover-groups'}
 foreach($arg in @($mode,$clients[0].Id.ToString(),'--agree-group-metadata-only')){$start.ArgumentList.Add($arg)}
 $process.StartInfo=$start;if(-not $process.Start()){throw 'Group host failed to launch.'};$launched=$true;$stderr=$process.StandardError.ReadToEndAsync()
 $groups=@{};$clock=[Diagnostics.Stopwatch]::StartNew();$next=$process.StandardOutput.ReadLineAsync()
 while($true){
  if(-not $next.Wait(1000)){if($clock.Elapsed.TotalSeconds -gt 110){throw 'Group host timeout.'};continue}
  $line=$next.GetAwaiter().GetResult();if($null -eq $line){break};if($line.Length -gt 8192){throw 'Oversized group metadata frame.'}
  $frame=$line | ConvertFrom-Json
  if($frame.Kind -eq 'Group'){
   $groups[$frame.Value.RoomId]=$frame.Value
   [pscustomobject]@{ClientPid=$clients[0].Id;ClientStartTicks=$clients[0].StartTime.ToUniversalTime().Ticks;At=[DateTimeOffset]::Now;CompleteListVerified=$false;Groups=@($groups.Values)} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $directory 'groups.json') -Encoding utf8
  }else{
   $safe=[pscustomobject]@{At=[DateTimeOffset]::Now;Kind=$frame.Kind;Value=$frame.Value;MetadataDirectory=$directory;MessageBodiesRead=$false}
   $safe | ConvertTo-Json -Compress -Depth 6 | Add-Content -LiteralPath (Join-Path $directory 'events.jsonl') -Encoding utf8
   $safe | ConvertTo-Json -Compress -Depth 6 | Write-Output
  }
  $next=$process.StandardOutput.ReadLineAsync()
 }
 $process.WaitForExit();[void]$stderr.GetAwaiter().GetResult();if($process.ExitCode -ne 0){throw ('Group discovery exit '+$process.ExitCode)}
 Write-Output ('Observed group count: '+$groups.Count+'; complete list not verified; no message bodies read.')
}finally{
 if($launched -and -not $process.HasExited){try{$process.StandardInput.WriteLine('stop');$process.StandardInput.Flush()}catch{};if(-not $process.WaitForExit(3000)){$process.Kill();$process.WaitForExit()}}
 $process.Dispose();$lock.Dispose()
}
