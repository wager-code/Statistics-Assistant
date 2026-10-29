param([string]$LogName=('wechat-probe-restart-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.json'))
$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
if([IO.Path]::GetFileName($LogName) -ne $LogName -or -not $LogName.EndsWith('.json')){throw 'LogName must be a JSON filename.'}
$restartLog=Join-Path $researchRoot ('artifacts\logs\'+$LogName)
if(Test-Path -LiteralPath $restartLog){throw 'Preserve earlier restart evidence.'}
$exe='D:\RJ\Weixin\Weixin.exe'
$dll='D:\RJ\Weixin\4.1.10.27\Weixin.dll'
if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne 'F487E4F56930456A25FB0D7B058C77E2DCD364E268D49BDFFF4DC0E3BE26BA36'){throw 'Test client fingerprint changed.'}
$main=@(Get-Process Weixin -ErrorAction SilentlyContinue | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -gt 0})
if($main.Count -ne 1 -or $main[0].Path -ne $exe){throw 'Exactly one known main test client is required.'}
$client=$main[0];$started=$client.StartTime
$rows=@(Get-CimInstance Win32_Process -Filter "Name='Weixin.exe'" | Where-Object ExecutablePath -EQ $exe)
[void]$client.CloseMainWindow()
if(-not $client.WaitForExit(4000)){
 $current=Get-Process -Id $client.Id -ErrorAction Stop
 if($current.StartTime -ne $started -or $current.Path -ne $exe){throw 'Target PID identity changed.'}
 Stop-Process -Id $current.Id;[void]$current.WaitForExit(5000)
}
foreach($row in $rows | Where-Object ProcessId -NE $client.Id){
 $child=Get-Process -Id $row.ProcessId -ErrorAction SilentlyContinue
 if($child -and $child.Path -eq $exe -and $child.StartTime.ToUniversalTime().Ticks -eq $row.CreationDate.ToUniversalTime().Ticks){Stop-Process -Id $child.Id}
}
$new=Start-Process -FilePath $exe -WindowStyle Normal -PassThru
[pscustomobject]@{PreviousPid=$client.Id;NewLaunchPid=$new.Id;At=[DateTimeOffset]::Now;Reason='Reload revised owned metadata probe after confirmed entry restoration'} | ConvertTo-Json |
 Tee-Object -FilePath $restartLog
