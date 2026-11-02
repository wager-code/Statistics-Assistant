param([Parameter(Mandatory)][string]$SourceBuild,[string]$Version="0.10.1",[string]$OutputDirectory,[string]$PreviewHostDirectory='',[switch]$KeepBuildCache,[switch]$UiOnly,[switch]$ManagedOnly,[switch]$PreviewOnly)
$ErrorActionPreference='Stop';$v09Root=Split-Path -Parent $PSScriptRoot
$v09Components=[IO.Path]::GetFullPath((Join-Path $v09Root $SourceBuild))
if(-not $v09Components.StartsWith($v09Root+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Components must be a complete source build under artifacts.'}
foreach($v09File in @('receiver/NativeGroupReceiverV08.dll','preview-host/NativeTargetPreview.exe','identity-host/NativeIdentityProbe.exe')){if(-not (Test-Path -LiteralPath (Join-Path $v09Components $v09File))){throw 'Complete source build missing.'}}
$v09Preview=if($PreviewHostDirectory){[IO.Path]::GetFullPath((Join-Path $v09Root $PreviewHostDirectory))}else{Join-Path $v09Components 'preview-host'}
if(-not $v09Preview.StartsWith($v09Root+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Preview host must stay under project artifacts.'}
foreach($v09Binding in @(@('ConfiguredMonitorManifest.g.cs','ExeSha256',(Join-Path $v09Components 'identity-host/NativeIdentityProbe.exe')),@('ConfiguredMonitorManifest.g.cs','DllSha256',(Join-Path $v09Components 'receiver/NativeGroupReceiverV08.dll')),@('PreviewHostManifest.g.cs','ExeSha256',(Join-Path $v09Preview 'NativeTargetPreview.exe')),@('GroupPipelineManifest.g.cs','DllSha256',(Join-Path $v09Preview 'NativeGroupNamePipeline.dll')),@('GroupDiscoveryManifest.g.cs','DllSha256',(Join-Path $v09Components 'groups-response/NativeGroupDiscovery.dll')),@('GroupDiscoveryManifest.g.cs','UiDllSha256',(Join-Path $v09Components 'groups-ui/NativeGroupDiscoveryUi.dll')),@('GroupDiscoveryManifest.g.cs','SessionDllSha256',(Join-Path $v09Components 'groups-session/NativeGroupSessionDiscovery.dll')))){
 $v09Text=[IO.File]::ReadAllText((Join-Path $v09Root ('src/MessageAssistant.Receiving/'+$v09Binding[0])))
 $v09Match=[regex]::Match($v09Text,'\b'+$v09Binding[1]+'\s*=\s*"([A-F0-9]{64})"')
 if(-not $v09Match.Success -or $v09Match.Groups[1].Value -ne (Get-FileHash -LiteralPath $v09Binding[2]).Hash){throw 'Source-generated fingerprints do not match these source-built components.'}
}
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$v09Output=Resolve-BuildOutput -Role Client -Override $OutputDirectory
Assert-SeparateBuildOutputs @($v09Components,$v09Output)
if(-not $v09Output.StartsWith($v09Root+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Managed output must stay under project artifacts.'}
if($v09Output.Equals($v09Components,[StringComparison]::OrdinalIgnoreCase)-or $v09Output.Equals($v09Preview,[StringComparison]::OrdinalIgnoreCase)){throw 'Managed output cannot overwrite native component roots.'}
if($UiOnly -and $ManagedOnly){throw 'Choose UiOnly or ManagedOnly, not both.'}
if($PreviewOnly -and -not ($UiOnly -or $ManagedOnly)){throw 'PreviewOnly requires UiOnly or ManagedOnly.'}
if($UiOnly -or $ManagedOnly){
 # A managed rebuild need not unload an identical native DLL from WeChat.
 # Verify every runtime file; guard and replace only owned managed outputs.
 $uiSource=Join-Path $v09Root 'src/MessageAssistant/bin/x64/Release/net8.0-windows10.0.19041.0/win-x64'
 $uiAllowed=@('MessageAssistant.dll','MessageAssistant.pri','MessageAssistant.pdb')
 if($ManagedOnly){foreach($assembly in @('MessageAssistant.Core','MessageAssistant.Storage','MessageAssistant.Receiving')){$uiAllowed+=@("$assembly.dll","$assembly.pdb")}}
 & (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory (Join-Path $v09Root 'src/MessageAssistant/bin') -AllowProjectCache
 $uiLooseXbf=@(Get-ChildItem -LiteralPath (Join-Path $v09Root 'src/MessageAssistant') -Filter '*.xaml' -File|ForEach-Object {$_.BaseName+'.xbf'})
 $uiChanges=@();$uiUnchanged=0
 foreach($uiFile in Get-ChildItem -LiteralPath $uiSource -File -Recurse){
  if(($uiFile.Attributes-band [IO.FileAttributes]::ReparsePoint)-ne 0){throw 'UI source cannot contain links.'}
  $uiRelative=[IO.Path]::GetRelativePath($uiSource,$uiFile.FullName)
  # Loose XBFs are build intermediates; the published PRI contains them.
  if($uiRelative-in $uiLooseXbf){continue}
  $uiTarget=Join-Path $v09Output $uiRelative
  if(-not(Test-Path -LiteralPath $uiTarget -PathType Leaf)){throw ('Runtime file missing from client: '+$uiRelative)}
  $uiBefore=(Get-FileHash -LiteralPath $uiTarget).Hash;$uiAfter=(Get-FileHash -LiteralPath $uiFile.FullName).Hash
  if($uiBefore-eq $uiAfter){$uiUnchanged++;continue}
  if($uiRelative-notin $uiAllowed){throw ('Runtime changed outside the selected update scope; full publish required: '+$uiRelative)}
  foreach($suffix in @('.ui-next','.ui-prior')){if(Test-Path -LiteralPath ($uiTarget+$suffix)){throw 'Previous UI update requires recovery before reuse.'}}
  $uiChanges+=@{Source=$uiFile.FullName;Target=$uiTarget;Relative=$uiRelative;Before=$uiBefore;After=$uiAfter}
 }
 if(-not(Test-Path -LiteralPath (Join-Path $uiSource 'MessageAssistant.dll'))){throw 'Build the WinUI project before UiOnly publication.'}
 if($uiChanges.Count){& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory @($uiChanges|ForEach-Object {$_.Target})}
 if(-not $PreviewOnly){
  try{
   foreach($change in $uiChanges){[IO.File]::Copy($change.Source,$change.Target+'.ui-next',$false);if((Get-FileHash -LiteralPath ($change.Target+'.ui-next')).Hash-ne $change.After){throw 'Staged UI hash mismatch.'}}
   foreach($change in $uiChanges){if((Get-FileHash -LiteralPath $change.Target).Hash-ne $change.Before){throw 'Client changed during UI update.'};[IO.File]::Replace($change.Target+'.ui-next',$change.Target,$change.Target+'.ui-prior')}
   foreach($change in $uiChanges){if((Get-FileHash -LiteralPath $change.Target).Hash-ne $change.After){throw 'Published UI hash mismatch.'}}
  }catch{
   foreach($change in $uiChanges){if(Test-Path -LiteralPath ($change.Target+'.ui-prior')){[IO.File]::Copy($change.Target+'.ui-prior',$change.Target,$true)}}
   throw
  }finally{foreach($change in $uiChanges){if(Test-Path -LiteralPath ($change.Target+'.ui-next')){Remove-Item -LiteralPath ($change.Target+'.ui-next')}}}
  foreach($change in $uiChanges){if(Test-Path -LiteralPath ($change.Target+'.ui-prior')){Remove-Item -LiteralPath ($change.Target+'.ui-prior')}}
 }
 [pscustomobject]@{Success=$true;UiOnly=[bool]$UiOnly;ManagedOnly=[bool]$ManagedOnly;PreviewOnly=[bool]$PreviewOnly;Directory=$v09Output;ChangedFiles=@($uiChanges|ForEach-Object {$_.Relative});UnchangedRuntimeFilesVerified=$uiUnchanged;NativeFilesOverwritten=$false;UserDataTouched=$false}|ConvertTo-Json -Depth 4
 return
}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $v09Output
$v09CacheProjects=@('src/MessageAssistant.Core','src/MessageAssistant.Storage','src/MessageAssistant.Receiving','src/MessageAssistant')
Register-ProjectBuildCaches $v09CacheProjects
Push-Location $v09Root
try{
 & dotnet publish src/MessageAssistant -c Release -p:Platform=x64 -p:RestorePackagesPath="$v09Root\packages" "-p:NativeReceiverArtifacts=$(Join-Path $v09Components 'receiver')" "-p:PreviewHostArtifacts=$v09Preview" "-p:IdentityArtifacts=$(Join-Path $v09Components 'identity-host')" "-p:ConfiguredReceiverArtifacts=$(Join-Path $v09Components 'identity-host')" "-p:GroupResponseArtifacts=$(Join-Path $v09Components 'groups-response')" "-p:GroupUiArtifacts=$(Join-Path $v09Components 'groups-ui')" "-p:GroupSessionArtifacts=$(Join-Path $v09Components 'groups-session')" -o $v09Output
 if($LASTEXITCODE -ne 0){throw 'Managed publish failed.'}
 if(-not $KeepBuildCache){$v09Removed=Clear-ProjectBuildCaches $v09CacheProjects;Write-Output ('Generated cache removed: '+$v09Removed+' bytes.')}

 [pscustomobject]@{Success=$true;Directory=$v09Output;LiveReceiverStarted=$false;OutputReused=$true;RunningAppOverwritten=$false}|ConvertTo-Json
}finally{Pop-Location}
