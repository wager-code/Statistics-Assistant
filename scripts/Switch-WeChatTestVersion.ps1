$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
$installer=Join-Path $researchRoot 'artifacts\client-reference\WeChatSetup-4.1.10.27-verified.exe'
$installRoot='D:\RJ\Weixin'
$exe=Join-Path $installRoot 'Weixin.exe'
$dll=Join-Path $installRoot '4.1.10.27\Weixin.dll'
if((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne '54203FC2B41983FA106B0AF0D67F86BEFC56CCD3DC1005D4BAB6DE8EA36B4F74'){throw 'Installer fingerprint mismatch.'}
$signature=Get-AuthenticodeSignature -LiteralPath $installer
if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike '*Tencent*'){throw 'Installer signature not verified.'}
if((Get-ItemProperty 'HKCU:\Software\Tencent\Weixin').InstallPath.TrimEnd('\') -ne $installRoot){throw 'Existing installation path changed.'}
$clientRows=@(Get-CimInstance Win32_Process -Filter "Name='Weixin.exe'" | Where-Object ExecutablePath -EQ $exe)
$primary=@(Get-Process Weixin -ErrorAction SilentlyContinue | Where-Object {@($_.Modules | Where-Object ModuleName -EQ 'Weixin.dll').Count -gt 0})
if($primary.Count -gt 1){throw 'More than one main WeChat process; do not interrupt an ambiguous account.'}
$clientRows | Select-Object ProcessId,ParentProcessId,ExecutablePath,CreationDate | ConvertTo-Json |
 Set-Content -LiteralPath (Join-Path $researchRoot 'artifacts\logs\wechat-version-switch-before.json') -Encoding utf8
if($primary.Count -eq 1){
 $main=$primary[0]
 if($main.Path -ne $exe){throw 'Main client path differs from authorized installation.'}
 $mainStart=$main.StartTime
 [void]$main.CloseMainWindow()
 if(-not $main.WaitForExit(4000)){
  $still=Get-Process -Id $main.Id -ErrorAction Stop
  if($still.StartTime -ne $mainStart -or $still.Path -ne $exe){throw 'Main PID identity changed.'}
  Stop-Process -Id $still.Id
  [void]$still.WaitForExit(5000)
 }
 foreach($row in $clientRows | Where-Object ProcessId -NE $main.Id){
  $child=Get-Process -Id $row.ProcessId -ErrorAction SilentlyContinue
  if($child -and $child.Path -eq $exe -and $child.StartTime.ToUniversalTime().Ticks -eq $row.CreationDate.ToUniversalTime().Ticks){Stop-Process -Id $child.Id}
 }
}
$setup=Start-Process -FilePath $installer -ArgumentList '/S /D=D:\RJ\Weixin' -Verb RunAs -WindowStyle Hidden -PassThru
[pscustomobject]@{InstallerPid=$setup.Id;StartedAt=[DateTimeOffset]::Now;TargetVersion='4.1.10.27';InstallRoot=$installRoot} | ConvertTo-Json |
 Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\wechat-version-switch-start.json')
$setup.WaitForExit()
$result=[pscustomobject]@{InstallerExitCode=$setup.ExitCode;CompletedAt=[DateTimeOffset]::Now;ExeVersion=$null;DllVersion=$null;DllSha256=$null;ExpectedBuildMatched=$false}
if(Test-Path -LiteralPath $exe){$result.ExeVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion}
if(Test-Path -LiteralPath $dll){$result.DllVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion;$result.DllSha256=(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash}
$result.ExpectedBuildMatched=$result.ExeVersion -eq '4.1.10.27' -and $result.DllVersion -eq '4.1.10.27' -and $result.DllSha256 -eq 'F487E4F56930456A25FB0D7B058C77E2DCD364E268D49BDFFF4DC0E3BE26BA36'
$result | ConvertTo-Json | Tee-Object -FilePath (Join-Path $researchRoot 'artifacts\logs\wechat-version-switch-result.json')
if(-not $result.ExpectedBuildMatched){throw 'Installed files do not match the verified target build.'}
if(-not (Get-Process Weixin -ErrorAction SilentlyContinue)) {Start-Process -FilePath $exe -WindowStyle Normal}
