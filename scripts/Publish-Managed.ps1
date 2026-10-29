param([Parameter(Mandatory)][string]$SourceBuild,[string]$Version="0.10")
$ErrorActionPreference='Stop';$v09Root=Split-Path -Parent $PSScriptRoot
$v09Components=[IO.Path]::GetFullPath((Join-Path $v09Root $SourceBuild))
if(-not $v09Components.StartsWith($v09Root+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Components must be a complete source build under artifacts.'}
foreach($v09File in @('receiver/NativeGroupReceiverV08.dll','preview-host/NativeTargetPreview.exe','identity-host/NativeIdentityProbe.exe')){if(-not (Test-Path -LiteralPath (Join-Path $v09Components $v09File))){throw 'Complete source build missing.'}}
foreach($v09Binding in @(@('ConfiguredMonitorManifest.g.cs','ExeSha256','identity-host/NativeIdentityProbe.exe'),@('ConfiguredMonitorManifest.g.cs','DllSha256','receiver/NativeGroupReceiverV08.dll'),@('PreviewHostManifest.g.cs','ExeSha256','preview-host/NativeTargetPreview.exe'))){
 $v09Text=[IO.File]::ReadAllText((Join-Path $v09Root ('src/MessageAssistant.Receiving/'+$v09Binding[0])))
 $v09Match=[regex]::Match($v09Text,$v09Binding[1]+'\s*=\s*"([A-F0-9]{64})"')
 if(-not $v09Match.Success -or $v09Match.Groups[1].Value -ne (Get-FileHash -LiteralPath (Join-Path $v09Components $v09Binding[2])).Hash){throw 'Source-generated fingerprints do not match this source build. Use a complete matched build; do not mix archived components.'}
}
$v09Relative=('artifacts/MessageAssistant-v'+$Version+'-')+[Guid]::NewGuid().ToString('N');$v09Output=Join-Path $v09Root $v09Relative
Push-Location $v09Root
try{
 & dotnet publish src/MessageAssistant -c Release -p:Platform=x64 -p:RestorePackagesPath="$v09Root\packages" "-p:NativeReceiverArtifacts=$(Join-Path $v09Components 'receiver')" "-p:PreviewHostArtifacts=$(Join-Path $v09Components 'preview-host')" "-p:IdentityArtifacts=$(Join-Path $v09Components 'identity-host')" "-p:ConfiguredReceiverArtifacts=$(Join-Path $v09Components 'identity-host')" "-p:GroupResponseArtifacts=$(Join-Path $v09Components 'groups-response')" "-p:GroupUiArtifacts=$(Join-Path $v09Components 'groups-ui')" "-p:GroupSessionArtifacts=$(Join-Path $v09Components 'groups-session')" -o $v09Output
 if($LASTEXITCODE -ne 0){throw 'Managed publish failed.'}
 [pscustomobject]@{Success=$true;Directory=$v09Output;LiveReceiverStarted=$false;ExistingAppOverwritten=$false}|ConvertTo-Json
}finally{Pop-Location}
