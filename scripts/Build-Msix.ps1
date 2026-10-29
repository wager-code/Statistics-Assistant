param([Parameter(Mandatory)][string]$ApplicationDirectory)
$ErrorActionPreference='Stop';$msixRoot=Split-Path -Parent $PSScriptRoot;$msixApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $msixApp.StartsWith($msixRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-or -not(Test-Path -LiteralPath (Join-Path $msixApp 'MessageAssistant.exe'))){throw 'Use an isolated complete build under artifacts.'}
$msixSdk=Get-ChildItem 'C:/Program Files (x86)/Windows Kits/10/bin' -Directory | Sort-Object Name -Descending | Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'x64/makeappx.exe')} | Select-Object -First 1
if(-not $msixSdk){throw 'Windows SDK makeappx.exe is missing; package not built.'}
$msixVersion=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $msixApp 'MessageAssistant.dll')).FileVersion)
$msixLabel=('{0}.{1}' -f $msixVersion.Major,$msixVersion.Minor)
$msixOutput=Join-Path $msixRoot ('artifacts/msix-v'+$msixLabel+'-'+[Guid]::NewGuid().ToString('N'));$msixStage=Join-Path $msixOutput 'package';[void](New-Item -ItemType Directory -Path $msixStage)
foreach($msixFile in Get-ChildItem -LiteralPath $msixApp -Recurse -File){
 $msixRelative=$msixFile.FullName.Substring($msixApp.Length+1)
 if($msixRelative -match '(^|\\)(data|logs|test-data)(\\|$)' -or $msixRelative -match '\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$|\.pdb$' -or $msixFile.Name -in @('MessageAssistant.Uninstall.exe','release-manifest.json')){continue}
 if($msixFile.Extension -eq '.json' -and $msixFile.Name -notmatch '\.(deps|runtimeconfig)\.json$' -and $msixRelative.Replace('\','/') -notmatch '^samples/import/[^/]+\.json$'){continue}
 $msixDestination=Join-Path $msixStage $msixRelative;[void](New-Item -ItemType Directory -Path (Split-Path -Parent $msixDestination) -Force);Copy-Item -LiteralPath $msixFile.FullName -Destination $msixDestination
}
[void](New-Item -ItemType Directory -Path (Join-Path $msixStage 'Assets'))
foreach($msixAsset in @('StoreLogo.png','Square150x150Logo.png','Square44x44Logo.png')){Copy-Item -LiteralPath (Join-Path $msixRoot ('src/NotificationProbe/Assets/'+$msixAsset)) -Destination (Join-Path $msixStage ('Assets/'+$msixAsset))}
$msixManifest=@'
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
 <Identity Name="Personal.WeChatMessageAssistant" Publisher="CN=WeChatMessageAssistant.Dev" Version="__VERSION__" ProcessorArchitecture="x64"/>
 <Properties><DisplayName>消息助手 V__LABEL__</DisplayName><PublisherDisplayName>Personal Tools</PublisherDisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
 <Resources><Resource Language="zh-CN"/><Resource Language="en-US"/></Resources>
 <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.19045.0"/></Dependencies>
 <Applications><Application Id="App" Executable="MessageAssistant.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="消息助手 V__LABEL__" Description="仅接收已开启群的新文字；本地识别与人工复核" BackgroundColor="#178462" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png"/></Application></Applications>
 <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
'@
$msixManifest=$msixManifest.Replace('__VERSION__',$msixVersion.ToString(4)).Replace('__LABEL__',$msixLabel)
[IO.File]::WriteAllText((Join-Path $msixStage 'AppxManifest.xml'),$msixManifest,[Text.UTF8Encoding]::new($false))
$msixPackage=Join-Path $msixOutput ('MessageAssistant-v'+$msixLabel+'-unsigned.msix')
& (Join-Path $msixSdk.FullName 'x64/makeappx.exe') pack /d $msixStage /p $msixPackage /v *> (Join-Path $msixOutput 'makeappx.log')
if($LASTEXITCODE -ne 0){Get-Content -LiteralPath (Join-Path $msixOutput 'makeappx.log') -Tail 25;throw 'MSIX packaging/manifest validation failed.'}
[pscustomobject]@{Success=$true;Package=$msixPackage;Sha256=(Get-FileHash -LiteralPath $msixPackage).Hash;Signed=$false;Installed=$false;CertificateCreatedOrTrusted=$false}|ConvertTo-Json | Set-Content -LiteralPath (Join-Path $msixOutput 'build-report.json') -Encoding utf8
Get-Content -LiteralPath (Join-Path $msixOutput 'build-report.json')
