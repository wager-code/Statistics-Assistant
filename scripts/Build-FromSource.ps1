param([switch]$RunManagedTests,[string]$ApplicationDirectory,[switch]$KeepBuildCache)
$ErrorActionPreference='Stop'
if($RunManagedTests){
 & (Join-Path $PSScriptRoot 'Test-Assistant.ps1')
 if($LASTEXITCODE -ne 0){throw 'Manual workflow tests failed.'}
}
& (Join-Path $PSScriptRoot 'Publish-Managed.ps1') -OutputDirectory $ApplicationDirectory -KeepBuildCache:$KeepBuildCache
