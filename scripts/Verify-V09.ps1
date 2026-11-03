param([Parameter(Mandatory)][string]$ApplicationDirectory,[switch]$SkipManaged,[switch]$IncludeAudit,[switch]$IncludeAccounts,[string]$OutputDirectory,[switch]$KeepBuildCache)
$ErrorActionPreference='Stop';$verifyRoot=Split-Path -Parent $PSScriptRoot
$verifyApp=[IO.Path]::GetFullPath($ApplicationDirectory);if(-not $verifyApp.StartsWith($verifyRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Verify only an isolated build under artifacts.'}
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$verifyRun=Resolve-BuildOutput -Role Verification -Override $OutputDirectory;if(-not $verifyRun.StartsWith($verifyRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Verification output must stay under project artifacts.'}
if($verifyRun.Equals($verifyApp,[StringComparison]::OrdinalIgnoreCase)-or $verifyRun.StartsWith($verifyApp+'\',[StringComparison]::OrdinalIgnoreCase)-or $verifyApp.StartsWith($verifyRun+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Verification data must be separate from the application.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $verifyRun
if(Test-Path -LiteralPath $verifyRun){
 $verifyOwner=Join-Path $verifyRun '.fixture-owner';$verifyPrior=Join-Path $verifyRun 'verification.json'
 $verifyOwned=(Test-Path -LiteralPath $verifyOwner)-and ([IO.File]::ReadAllText($verifyOwner)-eq 'MessageAssistant synthetic verification')
 if(-not $verifyOwned -and (Test-Path -LiteralPath $verifyPrior)){$verifyPriorReport=Get-Content -LiteralPath $verifyPrior -Raw|ConvertFrom-Json;$verifyOwned=$verifyPriorReport.SyntheticOnly -eq $true -and $verifyPriorReport.UserDatabaseTouched -eq $false}
 if(-not $verifyOwned){throw 'Refusing to reuse an existing directory without this verification script ownership marker/report.'}
}
[void](New-Item -ItemType Directory -Path $verifyRun -Force)
[IO.File]::WriteAllText((Join-Path $verifyRun '.fixture-owner'),'MessageAssistant synthetic verification')
$verifyResults=[Collections.Generic.List[object]]::new()
$verifyHashes=@{}
foreach($verifyFile in @('MessageAssistant.exe','MessageAssistant.dll','MessageAssistant.Core.dll','MessageAssistant.Storage.dll','MessageAssistant.Receiving.dll')){$verifyHashes[$verifyFile]=(Get-FileHash -LiteralPath (Join-Path $verifyApp $verifyFile)).Hash}
$verifyCacheProjects=@('src/MessageAssistant.Core','src/MessageAssistant.Storage','src/MessageAssistant.Receiving')+@(Get-ChildItem (Join-Path $verifyRoot 'tests') -Directory|Where-Object {Test-Path (Join-Path $_.FullName ($_.Name+'.csproj'))}|ForEach-Object {'tests/'+$_.Name})
if(-not $SkipManaged){Register-ProjectBuildCaches $verifyCacheProjects}
Push-Location $verifyRoot
try{
 if(-not $SkipManaged){& pwsh -NoProfile -File tests/BuildStorage.Tests.ps1;if($LASTEXITCODE -ne 0){throw 'Storage lifecycle checks failed.'}}
 if(-not $SkipManaged){foreach($verifyTest in @('MessageAssistant.Tests','MessageAssistant.Receiving.Tests','IdentityPreview.Tests','NativeIdentityPolicy.Tests','MonitorTargets.Tests','GroupMonitorProtocol.Tests','GroupMonitorPlan.Tests','NativeStorage.Tests','ReleaseAcceptance.Tests','Setup.Tests','RecordAudit.Tests')){
  $verifyLog=Join-Path $verifyRun ($verifyTest+'.log');& dotnet run --project ('tests/'+$verifyTest) -p:RestorePackagesPath="$verifyRoot\packages" *> $verifyLog
  if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $verifyLog -Tail 25;throw ($verifyTest+' failed.')}
  $verifyResults.Add([pscustomobject]@{Test=$verifyTest;Success=$true;SyntheticOnly=$true});Write-Output ($verifyTest+' passed')
 }}
 $verifyModes=@('native-workflow','data-workflow','monitor','receive','general','paste-workflow');if($IncludeAudit){$verifyModes+= 'audit-workflow'};if($IncludeAccounts){$verifyModes+='account-workflow'}
 foreach($verifyMode in $verifyModes){
  $verifyCase=Join-Path $verifyRun $verifyMode
  # Only reset this script's isolated fixture data. Never reuse real user data.
  if(Test-Path -LiteralPath $verifyCase){$verifyCasePath=[IO.Path]::GetFullPath($verifyCase);if(-not $verifyCasePath.StartsWith($verifyRun+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe fixture path.'};$verifyItems=@(Get-Item -LiteralPath $verifyCase)+@(Get-ChildItem -LiteralPath $verifyCase -Recurse -Force);if(@($verifyItems|Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint)-ne 0}).Count){throw 'Reparse point in fixture directory.'};Remove-Item -LiteralPath $verifyCasePath -Recurse -Force}
  $verifyFlag=switch($verifyMode){'general'{'--smoke-dir'}default{'--'+$verifyMode+'-smoke-dir'}}
  $verifyStart=[Diagnostics.ProcessStartInfo]::new((Join-Path $verifyApp 'MessageAssistant.exe'));$verifyStart.UseShellExecute=$false;$verifyStart.CreateNoWindow=$true;$verifyStart.ArgumentList.Add($verifyFlag);$verifyStart.ArgumentList.Add($verifyCase)
  $verifyProcess=[Diagnostics.Process]::Start($verifyStart)
  try{
   if(-not $verifyProcess.WaitForExit(55000)){ $verifyProcess.Kill();$verifyProcess.WaitForExit();throw ('UI timeout: '+$verifyMode) }
   $verifyReport=Get-Content -LiteralPath (Join-Path $verifyCase 'ui-workflow-smoke.json') -Raw | ConvertFrom-Json
   if($verifyProcess.ExitCode -ne 0 -or -not $verifyReport.Success){throw ('UI failed: '+$verifyMode+' '+($verifyReport|ConvertTo-Json -Compress -Depth 8))}
   $verifyResults.Add([pscustomobject]@{Test=('UI-'+$verifyMode);Success=$true;SyntheticOnly=$true});Write-Output ('UI-'+$verifyMode+' passed')
  }finally{$verifyProcess.Dispose()}
 }
 foreach($verifyFile in $verifyHashes.Keys){if((Get-FileHash -LiteralPath (Join-Path $verifyApp $verifyFile)).Hash-ne $verifyHashes[$verifyFile]){throw 'Client changed during verification.'}}
 [pscustomobject]@{Success=$true;SyntheticOnly=$true;ManagedTestsSkipped=[bool]$SkipManaged;LiveReceiverStarted=$false;UserDatabaseTouched=$false;Cases=$verifyResults;ClientHashes=$verifyHashes;Directory=$verifyRun}|ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $verifyRun 'verification.json') -Encoding utf8
 if(-not $KeepBuildCache -and -not $SkipManaged){$verifyRemoved=Clear-ProjectBuildCaches $verifyCacheProjects;Write-Output ('Generated test cache removed: '+$verifyRemoved+' bytes.')}
 Write-Output $verifyRun
}finally{Pop-Location}
