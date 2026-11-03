$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location $root
try{
 & (Join-Path $root 'tests/ManualOnly.Tests.ps1')
 & (Join-Path $root 'tests/BuildStorage.Tests.ps1')
 foreach($test in @('MessageAssistant.Tests','RecordAudit.Tests','ReleaseAcceptance.Tests','Setup.Tests')){
  & dotnet run --project "tests/$test" -p:RestorePackagesPath="$root\packages"
  if($LASTEXITCODE -ne 0){throw "$test failed"}
 }
}finally{Pop-Location}
