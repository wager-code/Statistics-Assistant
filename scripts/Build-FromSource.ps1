param([switch]$RunManagedTests)
$ErrorActionPreference='Stop';$sourceRoot=Split-Path -Parent $PSScriptRoot
$sourceRelative='artifacts/source-build-'+[Guid]::NewGuid().ToString('N')
$sourceOutput=Join-Path $sourceRoot $sourceRelative
function Assert-SourceStep([string]$description){if($LASTEXITCODE -ne 0){throw $description}}
function Write-SourceManifest([string]$relative,[string]$content){[IO.File]::WriteAllText((Join-Path $sourceRoot $relative),$content,[Text.UTF8Encoding]::new($false))}
Push-Location $sourceRoot
try{
 # Every native build runs its own lab before publishing fingerprints. These are
 # hashes of this build, not a switch claiming a new WeChat version was verified.
 & pwsh -NoProfile -File scripts/Build-NativeGroupReceiver.ps1 -OutputDirectory ($sourceRelative+'/receiver') -LibraryName NativeGroupReceiverV08
 Assert-SourceStep 'Receiver source build/lab failed'
 & pwsh -NoProfile -File scripts/Build-GroupDiscovery.ps1 -OutputDirectory ($sourceRelative+'/groups-response')
 Assert-SourceStep 'Response metadata build/lab failed'
 & pwsh -NoProfile -File scripts/Build-GroupDiscovery.ps1 -UiSource -OutputDirectory ($sourceRelative+'/groups-ui')
 Assert-SourceStep 'UI metadata build/lab failed'
 & pwsh -NoProfile -File scripts/Build-GroupDiscovery.ps1 -SessionSource -OutputDirectory ($sourceRelative+'/groups-session')
 Assert-SourceStep 'Session metadata build/lab failed'
 & pwsh -NoProfile -File scripts/Build-GroupNameParser.ps1 -OutputDirectory ($sourceRelative+'/name-parser')
 Assert-SourceStep 'Name parser build/lab failed'
 & pwsh -NoProfile -File scripts/Build-GroupDiscovery.ps1 -PipelineSource -OutputDirectory ($sourceRelative+'/groups-pipeline')
 Assert-SourceStep 'Group metadata pipeline build/lab failed'
 $sourceNative=Join-Path $sourceOutput 'receiver'
 $sourceNativeHash=(Get-FileHash -LiteralPath (Join-Path $sourceNative 'NativeGroupReceiverV08.dll')).Hash
 Write-SourceManifest 'src/NativeIdentityProbe/ProbeManifest.g.cs' "internal static class ProbeManifest {internal const string DllSha256=`"$sourceNativeHash`";}`n"
 $sourcePreview=Join-Path $sourceOutput 'preview-host'
 & dotnet publish src/NativeTargetPreview -c Release -p:RestorePackagesPath="$sourceRoot\packages" -o $sourcePreview
 Assert-SourceStep 'Preview host source build failed'
 foreach($sourcePair in @(@('receiver/NativeGroupReceiver.dll','NativeGroupReceiver.dll'),@('groups-response/NativeGroupDiscovery.dll','NativeGroupDiscovery.dll'),@('groups-ui/NativeGroupDiscoveryUi.dll','NativeGroupDiscoveryUi.dll'),@('groups-session/NativeGroupSessionDiscovery.dll','NativeGroupSessionDiscovery.dll'),@('name-parser/NativeGroupNameParser.dll','NativeGroupNameParser.dll'),@('groups-pipeline/NativeGroupNamePipeline.dll','NativeGroupNamePipeline.dll'))){Copy-Item -LiteralPath (Join-Path $sourceOutput $sourcePair[0]) -Destination (Join-Path $sourcePreview $sourcePair[1])}
 $sourcePreviewHash=(Get-FileHash -LiteralPath (Join-Path $sourcePreview 'NativeTargetPreview.exe')).Hash
 Write-SourceManifest 'src/MessageAssistant.Receiving/PreviewHostManifest.g.cs' "namespace MessageAssistant.Receiving;public static class PreviewHostManifest {public const string ExeSha256=`"$sourcePreviewHash`";}`n"
 $sourceIdentity=Join-Path $sourceOutput 'identity-host'
 & dotnet publish src/NativeIdentityProbe -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:RestorePackagesPath="$sourceRoot\packages" -o $sourceIdentity
 Assert-SourceStep 'Identity/continuous host source build failed'
 Copy-Item -LiteralPath (Join-Path $sourceNative 'NativeGroupReceiverV08.dll') -Destination (Join-Path $sourceIdentity 'NativeGroupReceiverV08.dll')
 $sourceIdentityHash=(Get-FileHash -LiteralPath (Join-Path $sourceIdentity 'NativeIdentityProbe.exe')).Hash
 foreach($sourceManifest in @('IdentityPreviewManifest','ConfiguredMonitorManifest')){Write-SourceManifest ('src/MessageAssistant.Receiving/'+$sourceManifest+'.g.cs') "namespace MessageAssistant.Receiving;public static class $sourceManifest {public const string ExeSha256=`"$sourceIdentityHash`";public const string DllSha256=`"$sourceNativeHash`";}`n"}
 if($RunManagedTests){foreach($sourceTest in @('MessageAssistant.Tests','MessageAssistant.Receiving.Tests','IdentityPreview.Tests','NativeIdentityPolicy.Tests','MonitorTargets.Tests','GroupMonitorProtocol.Tests','GroupMonitorPlan.Tests','NativeStorage.Tests','ReleaseAcceptance.Tests','Setup.Tests','RecordAudit.Tests')){& dotnet run --project ('tests/'+$sourceTest+'/'+$sourceTest+'.csproj') -p:RestorePackagesPath="$sourceRoot\packages";Assert-SourceStep ($sourceTest+' failed')}}
 $sourceApp=Join-Path $sourceOutput 'MessageAssistant'
 & dotnet publish src/MessageAssistant -c Release -p:Platform=x64 -p:RestorePackagesPath="$sourceRoot\packages" "-p:NativeReceiverArtifacts=$sourceNative" "-p:PreviewHostArtifacts=$sourcePreview" "-p:IdentityArtifacts=$sourceIdentity" "-p:ConfiguredReceiverArtifacts=$sourceIdentity" "-p:GroupResponseArtifacts=$(Join-Path $sourceOutput 'groups-response')" "-p:GroupUiArtifacts=$(Join-Path $sourceOutput 'groups-ui')" "-p:GroupSessionArtifacts=$(Join-Path $sourceOutput 'groups-session')" -o $sourceApp
 Assert-SourceStep 'WinUI source build failed'
 [pscustomobject]@{Success=$true;Output=$sourceApp;NativeLabsPassed=$true;ManagedTestsRequested=[bool]$RunManagedTests;WeChatVersion='4.1.10.27 only';LiveWeChatStarted=$false;UserDataCopied=$false} | ConvertTo-Json
}finally{Pop-Location}
