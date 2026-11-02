param([switch]$RunManagedTests,[string]$OutputDirectory,[string]$ApplicationDirectory,[switch]$KeepBuildCache)
$ErrorActionPreference='Stop';$sourceRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$sourceOutput=Resolve-BuildOutput -Role Native -Override $OutputDirectory
$sourceApp=Resolve-BuildOutput -Role Client -Override $ApplicationDirectory
Assert-SeparateBuildOutputs @($sourceOutput,$sourceApp)
if(-not $sourceOutput.StartsWith($sourceRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Source build must stay under project artifacts.'}
$sourceRelative=[IO.Path]::GetRelativePath($sourceRoot,$sourceOutput)
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory @($sourceOutput,$sourceApp)
function Assert-SourceStep([string]$description){if($LASTEXITCODE -ne 0){throw $description}}
function Write-SourceManifest([string]$relative,[string]$content){[IO.File]::WriteAllText((Join-Path $sourceRoot $relative),$content,[Text.UTF8Encoding]::new($false))}
$sourceCacheProjects=@('src/MessageAssistant.Core','src/MessageAssistant.Storage','src/MessageAssistant.Receiving','src/MessageAssistant','src/NativeTargetPreview','src/NativeIdentityProbe')
if($RunManagedTests){$sourceCacheProjects+=@(Get-ChildItem (Join-Path $sourceRoot 'tests') -Directory|Where-Object {Test-Path (Join-Path $_.FullName ($_.Name+'.csproj'))}|ForEach-Object {'tests/'+$_.Name})}
Register-ProjectBuildCaches $sourceCacheProjects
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
 if($RunManagedTests){& pwsh -NoProfile -File tests/BuildStorage.Tests.ps1;Assert-SourceStep 'Storage lifecycle checks failed'}
 if($RunManagedTests){foreach($sourceTest in @('MessageAssistant.Tests','MessageAssistant.Receiving.Tests','IdentityPreview.Tests','NativeIdentityPolicy.Tests','MonitorTargets.Tests','GroupMonitorProtocol.Tests','GroupMonitorPlan.Tests','NativeStorage.Tests','ReleaseAcceptance.Tests','Setup.Tests','RecordAudit.Tests')){& dotnet run --project ('tests/'+$sourceTest+'/'+$sourceTest+'.csproj') -p:RestorePackagesPath="$sourceRoot\packages";Assert-SourceStep ($sourceTest+' failed')}}
 & pwsh -NoProfile -File scripts/Publish-Managed.ps1 -SourceBuild $sourceRelative -OutputDirectory $sourceApp -PreviewHostDirectory $sourcePreview -KeepBuildCache:$KeepBuildCache
 Assert-SourceStep 'WinUI source build failed'
 if(-not $KeepBuildCache){$sourceRemoved=Clear-ProjectBuildCaches $sourceCacheProjects;Write-Output ('Generated cache removed: '+$sourceRemoved+' bytes; incremental obj metadata retained.')}
 [pscustomobject]@{Success=$true;Output=$sourceApp;NativeLabsPassed=$true;ManagedTestsRequested=[bool]$RunManagedTests;WeChatVersion='4.1.10.27 only';LiveWeChatStarted=$false;UserDataCopied=$false} | ConvertTo-Json
}finally{Pop-Location}
