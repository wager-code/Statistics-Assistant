param([Parameter(Mandatory)][string]$ApplicationDirectory,[switch]$SkipManaged,[switch]$IncludeAudit)
$ErrorActionPreference='Stop';$verifyRoot=Split-Path -Parent $PSScriptRoot
$verifyApp=[IO.Path]::GetFullPath($ApplicationDirectory);if(-not $verifyApp.StartsWith($verifyRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Verify only an isolated build under artifacts.'}
$verifyRun=Join-Path $verifyRoot ('artifacts/v09-verification-'+[Guid]::NewGuid().ToString('N'));[void](New-Item -ItemType Directory -Path $verifyRun)
$verifyResults=[Collections.Generic.List[object]]::new()
Push-Location $verifyRoot
try{
 if(-not $SkipManaged){foreach($verifyTest in @('MessageAssistant.Tests','MessageAssistant.Receiving.Tests','IdentityPreview.Tests','NativeIdentityPolicy.Tests','MonitorTargets.Tests','GroupMonitorProtocol.Tests','GroupMonitorPlan.Tests','NativeStorage.Tests','ReleaseAcceptance.Tests','Setup.Tests','RecordAudit.Tests')){
  $verifyLog=Join-Path $verifyRun ($verifyTest+'.log');& dotnet run --project ('tests/'+$verifyTest) -p:RestorePackagesPath="$verifyRoot\packages" *> $verifyLog
  if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $verifyLog -Tail 25;throw ($verifyTest+' failed.')}
  $verifyResults.Add([pscustomobject]@{Test=$verifyTest;Success=$true;SyntheticOnly=$true});Write-Output ($verifyTest+' passed')
 }}
 $verifyModes=@('native-workflow','data-workflow','monitor','receive','general');if($IncludeAudit){$verifyModes+= 'audit-workflow'}
 foreach($verifyMode in $verifyModes){
  $verifyCase=Join-Path $verifyRun $verifyMode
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
 [pscustomobject]@{Success=$true;SyntheticOnly=$true;ManagedTestsSkipped=[bool]$SkipManaged;LiveReceiverStarted=$false;UserDatabaseTouched=$false;Cases=$verifyResults;Directory=$verifyRun}|ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $verifyRun 'verification.json') -Encoding utf8
 Write-Output $verifyRun
}finally{Pop-Location}
