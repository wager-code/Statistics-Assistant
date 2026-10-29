param([string]$ClientDll = 'D:\RJ\Weixin\4.1.2.17\Weixin.dll')
$ErrorActionPreference = 'Stop'
$researchRoot = Split-Path -Parent $PSScriptRoot
$packages = Join-Path $researchRoot 'packages'
$logs = Join-Path $researchRoot 'artifacts\logs'
[void](New-Item -ItemType Directory -Path $logs -Force)
foreach ($project in @('OpenHookAdapter.Tests','SdkMetadata.Tests')) {
 $projectFile = Join-Path $researchRoot ('tests\' + $project + '\' + $project + '.csproj')
 & dotnet run --project $projectFile -c Release (('-p:RestorePackagesPath={0}' -f $packages)) 2>&1 |
  Tee-Object -FilePath (Join-Path $logs ($project + '.txt'))
 if ($LASTEXITCODE -ne 0) { throw ('Test failed: ' + $project) }
}
$researchProject = Join-Path $researchRoot 'src\HookResearchProbe\HookResearchProbe.csproj'
$publishDirectory = Join-Path $researchRoot 'artifacts\HookResearchProbe'
& dotnet publish $researchProject -c Release --no-restore -o $publishDirectory 2>&1 |
 Tee-Object -FilePath (Join-Path $logs 'open-hook-build.txt')
if ($LASTEXITCODE -ne 0) { throw 'Research build failed.' }
$preflight = Join-Path $logs 'open-hook-local-preflight.json'
& (Join-Path $publishDirectory 'HookResearchProbe.exe') --open-hook-preflight $ClientDll > $preflight
$preflightExitCode = $LASTEXITCODE
if ($preflightExitCode -ne 3) { throw ('Preflight did not return its intentional research-blocked code: ' + $preflightExitCode) }
$result = Get-Content -LiteralPath $preflight -Raw | ConvertFrom-Json
if ($result.Readiness.AutomaticAttachmentAllowed -or $result.NativeCodeLoaded -or $result.InjectionAttempted -or $result.RealWeChatReceptionVerified) {
 throw 'Unverified source must not claim automatic attachment or actual message reception.'
}
[pscustomobject]@{ SyntheticAdapterTestsPassed=$true;MetadataTestsPassed=$true;BuildPassed=$true;
 PreflightExitCode=$preflightExitCode;ActualVersion=$result.Binary.Version;SourceVersion=$result.SourceVersion;
 Blocker=$result.Readiness.Blocker;AutomaticAttachmentAllowed=$false;RealReceptionVerified=$false } |
 ConvertTo-Json | Tee-Object -FilePath (Join-Path $logs 'open-hook-validation-summary.json')
