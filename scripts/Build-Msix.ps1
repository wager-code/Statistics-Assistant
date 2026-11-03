param([Parameter(Mandatory)][string]$ApplicationDirectory,[string]$OutputDirectory,[switch]$KeepIntermediates)
$ErrorActionPreference='Stop';$msixRoot=Split-Path -Parent $PSScriptRoot;$msixApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $msixApp.StartsWith($msixRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-or -not(Test-Path -LiteralPath (Join-Path $msixApp 'MessageAssistant.exe'))){throw 'Use an isolated complete build under artifacts.'}
$msixSdk=Get-ChildItem 'C:/Program Files (x86)/Windows Kits/10/bin' -Directory | Sort-Object Name -Descending | Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'x64/makeappx.exe')} | Select-Object -First 1
if(-not $msixSdk){throw 'Windows SDK makeappx.exe is missing; package not built.'}
& (Join-Path $PSScriptRoot 'Copy-DeliveryDocumentation.ps1') -ApplicationDirectory $msixApp
$msixVersion=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $msixApp 'MessageAssistant.dll')).FileVersion)
$msixLabel=('{0}.{1}' -f $msixVersion.Major,$msixVersion.Minor)
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$msixOutput=Resolve-BuildOutput -Role Msix -Override $OutputDirectory
if($msixOutput.Equals($msixApp,[StringComparison]::OrdinalIgnoreCase)-or $msixApp.StartsWith($msixOutput+'\',[StringComparison]::OrdinalIgnoreCase)-or $msixOutput.StartsWith($msixApp+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Package output and application must be separate.'}
& (Join-Path $PSScriptRoot 'Reset-OwnedPackageOutput.ps1') -Directory $msixOutput | Out-Null
$msixStage=Join-Path $msixOutput 'package';[void](New-Item -ItemType Directory -Path $msixStage)
foreach($msixFile in Get-ChildItem -LiteralPath $msixApp -Recurse -File){
 $msixRelative=$msixFile.FullName.Substring($msixApp.Length+1)
 if($msixRelative -match '(^|\\)(data|logs|test-data)(\\|$)' -or $msixRelative -match '\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$|\.pdb$' -or $msixFile.Name -in @('MessageAssistant.Uninstall.exe','release-manifest.json')){continue}
 if($msixFile.Extension -eq '.json' -and $msixFile.Name -notmatch '\.(deps|runtimeconfig)\.json$' -and $msixRelative.Replace('\','/') -notmatch '^samples/import/[^/]+\.json$'){continue}
 if($msixFile.Extension -eq '.md' -and $msixRelative -notmatch '\\|/' -and $msixRelative -notin @('README.md','design-qa.md')){continue}
 $msixDestination=Join-Path $msixStage $msixRelative;[void](New-Item -ItemType Directory -Path (Split-Path -Parent $msixDestination) -Force);Copy-Item -LiteralPath $msixFile.FullName -Destination $msixDestination
}
[void](New-Item -ItemType Directory -Path (Join-Path $msixStage 'Assets'))
foreach($msixAsset in @('StoreLogo.png','Square150x150Logo.png','Square44x44Logo.png')){Copy-Item -LiteralPath (Join-Path $msixRoot ('src/MessageAssistant.Setup/Assets/'+$msixAsset)) -Destination (Join-Path $msixStage ('Assets/'+$msixAsset))}
$msixManifest=@'
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10" xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap desktop com rescap">
 <Identity Name="Personal.WeChatMessageAssistant" Publisher="CN=WeChatMessageAssistant.Dev" Version="__VERSION__" ProcessorArchitecture="x64"/>
 <Properties><DisplayName>消息助手 V__LABEL__</DisplayName><PublisherDisplayName>Personal Tools</PublisherDisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
 <Resources><Resource Language="zh-CN"/><Resource Language="en-US"/></Resources>
 <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.19045.0"/></Dependencies>
 <Applications><Application Id="App" Executable="MessageAssistant.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="消息助手 V__LABEL__" Description="本地消息管理、识别与人工复核；真实接入待验收" BackgroundColor="#178462" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png"/>
 <Extensions>
  <desktop:Extension Category="windows.toastNotificationActivation"><desktop:ToastNotificationActivation ToastActivatorCLSID="E49DC158-6876-4C28-A83C-F84F27C7A19F"/></desktop:Extension>
  <com:Extension Category="windows.comServer"><com:ComServer><com:ExeServer Executable="MessageAssistant.exe" DisplayName="消息助手提醒" Arguments="----AppNotificationActivated:"><com:Class Id="E49DC158-6876-4C28-A83C-F84F27C7A19F" DisplayName="消息助手提醒"/></com:ExeServer></com:ComServer></com:Extension>
  <desktop:Extension Category="windows.startupTask" Executable="MessageAssistant.exe" EntryPoint="Windows.FullTrustApplication"><desktop:StartupTask TaskId="WeChatMessageAssistant" Enabled="false" DisplayName="消息助手"/></desktop:Extension>
 </Extensions></Application></Applications>
 <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
'@
$msixManifest=$msixManifest.Replace('__VERSION__',$msixVersion.ToString(4)).Replace('__LABEL__',$msixLabel)
[IO.File]::WriteAllText((Join-Path $msixStage 'AppxManifest.xml'),$msixManifest,[Text.UTF8Encoding]::new($false))
$msixPackage=Join-Path $msixOutput ('MessageAssistant-v'+$msixLabel+'-unsigned.msix')
& (Join-Path $msixSdk.FullName 'x64/makeappx.exe') pack /d $msixStage /p $msixPackage /v *> (Join-Path $msixOutput 'makeappx.log')
if($LASTEXITCODE -ne 0){Get-Content -LiteralPath (Join-Path $msixOutput 'makeappx.log') -Tail 25;throw 'MSIX packaging/manifest validation failed.'}
[pscustomobject]@{Success=$true;Package=$msixPackage;Sha256=(Get-FileHash -LiteralPath $msixPackage).Hash;Signed=$false;Installed=$false;CertificateCreatedOrTrusted=$false;AppHashes=[pscustomobject]@{Exe=(Get-FileHash -LiteralPath (Join-Path $msixApp 'MessageAssistant.exe')).Hash;Dll=(Get-FileHash -LiteralPath (Join-Path $msixApp 'MessageAssistant.dll')).Hash}}|ConvertTo-Json | Set-Content -LiteralPath (Join-Path $msixOutput 'build-report.json') -Encoding utf8
$msixReportFile=Join-Path $msixOutput 'build-report.json';$msixReport=Get-Content -LiteralPath $msixReportFile -Raw|ConvertFrom-Json
foreach($component in @('Core','Storage','Receiving')){$msixReport.AppHashes|Add-Member -NotePropertyName $component -NotePropertyValue (Get-FileHash -LiteralPath (Join-Path $msixApp ('MessageAssistant.'+$component+'.dll'))).Hash -Force}
$msixReport|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $msixReportFile -Encoding utf8
Complete-PackageStorage -Kind Msix -Directory $msixOutput -KeepIntermediates:$KeepIntermediates | ConvertTo-Json -Depth 6
