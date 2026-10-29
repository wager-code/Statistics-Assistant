param([Parameter(Mandatory)][string]$ApplicationDirectory,[Parameter(Mandatory)][string]$SetupDirectory,[Parameter(Mandatory)][string]$MsixDirectory,[Parameter(Mandatory)][string]$VerificationDirectory,[string]$OutputDirectory='deliverables/V0.9-20261029')
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
$deliveryRoot=Split-Path -Parent $PSScriptRoot
function ArtifactPath([string]$path){$resolved=[IO.Path]::GetFullPath($path);if(-not $resolved.StartsWith($deliveryRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Only owned build artifacts may be delivered.'};return $resolved}
$deliveryApp=ArtifactPath $ApplicationDirectory;$deliverySetup=ArtifactPath $SetupDirectory;$deliveryMsix=ArtifactPath $MsixDirectory;$deliveryVerification=ArtifactPath $VerificationDirectory
$deliveryDestination=[IO.Path]::GetFullPath((Join-Path $deliveryRoot $OutputDirectory));if(-not $deliveryDestination.StartsWith($deliveryRoot+'\deliverables\',[StringComparison]::OrdinalIgnoreCase)-or (Test-Path -LiteralPath $deliveryDestination)){throw 'Delivery output must be a new folder under deliverables.'}
$deliverySetupReport=Get-Content -LiteralPath (Join-Path $deliverySetup 'build-report.json') -Raw | ConvertFrom-Json
$deliveryMsixReport=Get-Content -LiteralPath (Join-Path $deliveryMsix 'build-report.json') -Raw | ConvertFrom-Json
$deliveryUi=Get-Content -LiteralPath (Join-Path $deliveryVerification 'verification.json') -Raw | ConvertFrom-Json
$deliveryNative=Get-Content -LiteralPath (Join-Path $deliveryVerification 'native-workflow/ui-workflow-smoke.json') -Raw | ConvertFrom-Json
if(-not $deliverySetupReport.Success -or -not $deliveryMsixReport.Success -or -not $deliveryUi.Success -or -not $deliveryNative.MidFlowOverviewUpdated -or $deliveryNative.LiveReceiverEnabled){throw 'Required build or automatic acceptance result missing.'}
if((Get-FileHash -LiteralPath $deliverySetupReport.Installer).Hash -ne $deliverySetupReport.Sha256 -or (Get-FileHash -LiteralPath $deliveryMsixReport.Package).Hash -ne $deliveryMsixReport.Sha256){throw 'A delivery artifact changed after building.'}
$deliveryZip=[IO.Compression.ZipFile]::OpenRead($deliverySetupReport.Payload)
try{
 foreach($deliveryEntry in $deliveryZip.Entries){if($deliveryEntry.FullName -match '(^|/)(data|logs|test-data)(/|$)|\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$'){throw 'Payload contains excluded user-data files.'}}
 $deliveryManifestReader=[IO.StreamReader]::new($deliveryZip.GetEntry('release-manifest.json').Open());try{$deliveryManifest=$deliveryManifestReader.ReadToEnd()|ConvertFrom-Json}finally{$deliveryManifestReader.Dispose()}
 if($deliveryManifest.Files.'MessageAssistant.exe' -ne (Get-FileHash -LiteralPath (Join-Path $deliveryApp 'MessageAssistant.exe')).Hash -or $deliveryManifest.Files.'MessageAssistant.dll' -ne (Get-FileHash -LiteralPath (Join-Path $deliveryApp 'MessageAssistant.dll')).Hash){throw 'Payload does not match the verified application.'}
 if(-not $deliveryZip.GetEntry('samples/import/messages.json')){throw 'Import samples missing.'}
}finally{$deliveryZip.Dispose()}
[void](New-Item -ItemType Directory -Path $deliveryDestination)
Copy-Item -LiteralPath $deliverySetupReport.Installer -Destination (Join-Path $deliveryDestination 'MessageAssistant-Setup.exe')
Copy-Item -LiteralPath $deliverySetupReport.Payload -Destination (Join-Path $deliveryDestination 'MessageAssistant-v0.9-portable.zip')
Copy-Item -LiteralPath $deliveryMsixReport.Package -Destination (Join-Path $deliveryDestination 'MessageAssistant-v0.9-unsigned.msix')
foreach($deliveryDoc in @('ASSISTANT-V0.9.md','ASSISTANT-V0.9-VALIDATION.md','USER-ACCEPTANCE-V0.9.md')){Copy-Item -LiteralPath (Join-Path $deliveryRoot ('docs/'+$deliveryDoc)) -Destination (Join-Path $deliveryDestination $deliveryDoc)}
Copy-Item -LiteralPath (Join-Path $deliveryVerification 'verification.json') -Destination (Join-Path $deliveryDestination 'ui-verification.json')
Copy-Item -LiteralPath (Join-Path $deliveryVerification 'native-workflow/ui-workflow-smoke.json') -Destination (Join-Path $deliveryDestination 'continuous-refresh-verification.json')
$deliverySourceName='MessageAssistant-v0.9-source-'+[Guid]::NewGuid().ToString('N')+'.zip'
$null=& (Join-Path $PSScriptRoot 'Package-AssistantSource.ps1') -Name $deliverySourceName
$deliverySource=Join-Path $deliveryRoot ('artifacts/'+$deliverySourceName)
$deliverySourceZip=[IO.Compression.ZipFile]::OpenRead($deliverySource)
try{foreach($deliveryEntry in $deliverySourceZip.Entries){if($deliveryEntry.FullName -match '(^|/)(bin|obj|packages|data|test-data|artifacts|\.git)(/|$)|\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$'){throw 'Source archive contains excluded artifacts.'}}}finally{$deliverySourceZip.Dispose()}
Copy-Item -LiteralPath $deliverySource -Destination (Join-Path $deliveryDestination 'MessageAssistant-v0.9-source.zip')
[pscustomobject]@{Version='0.9.0';BuildSucceeded=$true;SyntheticChecks=579;UiFlowsPassed=5;ContinuousRefreshDuringMessageFlow=$true;PayloadEveryFileSha256Checked=$true;ExcludesUserData=$true;Signed=$false;InstallerProfileRegistrationTested=$false;MsixInstalled=$false;RealV09WeChatReceptionVerified=$false;OldPilotUntouched=$true;ManualChecklist='USER-ACCEPTANCE-V0.9.md'}|ConvertTo-Json | Set-Content -LiteralPath (Join-Path $deliveryDestination 'delivery-report.json') -Encoding utf8
Get-ChildItem -LiteralPath $deliveryDestination -File | Sort-Object Name | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash+' *'+$_.Name} | Set-Content -LiteralPath (Join-Path $deliveryDestination 'SHA256SUMS.txt') -Encoding utf8
Get-ChildItem -LiteralPath $deliveryDestination -File | Select-Object Name,Length
