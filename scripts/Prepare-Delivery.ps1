param([string]$ApplicationDirectory,[string]$SetupDirectory,[string]$MsixDirectory,[string]$VerificationDirectory,[string]$OutputDirectory='deliverables/current',[switch]$AllowOlderPackages,[switch]$ClientOnly=$true)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$deliveryApp=Resolve-BuildOutput Client $ApplicationDirectory
$deliverySetup=Resolve-BuildOutput Installer $SetupDirectory
$deliveryMsix=Resolve-BuildOutput Msix $MsixDirectory
$deliveryVerification=Resolve-BuildOutput Verification $VerificationDirectory
Assert-SeparateBuildOutputs @($deliveryApp,$deliverySetup,$deliveryMsix,$deliveryVerification)
$destination=[IO.Path]::GetFullPath((Join-Path $BuildStorageRoot $OutputDirectory)).TrimEnd('\','/')
if(-not $destination.StartsWith($BuildStorageRoot+'\deliverables\',[StringComparison]::OrdinalIgnoreCase)){throw 'Delivery index must stay under project deliverables.'}
for($part=$destination;$part -and $part.StartsWith($BuildStorageRoot,[StringComparison]::OrdinalIgnoreCase);$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and ((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Delivery index path cannot contain links.'}}
$owner=Join-Path $destination '.delivery-index-owner'
if((Test-Path -LiteralPath $destination)-and (-not(Test-Path -LiteralPath $owner)-or [IO.File]::ReadAllText($owner)-ne 'MessageAssistant delivery index')){throw 'Existing delivery folder is not owned by this index script.'}
foreach($name in @('README.md','delivery-report.json','.delivery-index-owner')){if((Test-Path -LiteralPath (Join-Path $destination $name))-and ((Get-Item -LiteralPath (Join-Path $destination $name)).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Delivery index file cannot be a link.'}}
if($ClientOnly){
 $ui=Get-Content -LiteralPath (Join-Path $deliveryVerification 'verification.json') -Raw|ConvertFrom-Json
 if(-not $ui.Success -or -not($ui.Cases|Where-Object {$_.Test-eq 'UI-paste-workflow'-and $_.Success})){throw 'Current manual workflow verification required.'}
 foreach($name in @('MessageAssistant.exe','MessageAssistant.dll','MessageAssistant.Core.dll','MessageAssistant.Storage.dll')){if($ui.ClientHashes.$name-ne (Get-FileHash -LiteralPath (Join-Path $deliveryApp $name)).Hash){throw 'Current-client verification hashes required.'}}
 $report=[pscustomobject]@{Version=([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $deliveryApp 'MessageAssistant.dll')).FileVersion);IndexOnly=$true;Application=$deliveryApp;Installer=$null;Msix=$null;PackageNotice='当前仅维护免安装客户端；过期安装包已清理，需要时再构建。';Verification=$deliveryVerification;UiFlowsPassed=@($ui.Cases|Where-Object {$_.Test-like 'UI-*'-and $_.Success}).Count;Signed=$false;Installed=$false}
 [void](New-Item -ItemType Directory -Path $destination -Force);[IO.File]::WriteAllText($owner,'MessageAssistant delivery index')
 $report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $destination 'delivery-report.json') -Encoding utf8
 @("# 当前免安装客户端","",$report.PackageNotice,"","- 程序：[$deliveryApp/MessageAssistant.exe]($deliveryApp/MessageAssistant.exe)","- 源码说明：[$BuildStorageRoot/README.md]($BuildStorageRoot/README.md)","- 隔离自动检查：[$deliveryVerification/verification.json]($deliveryVerification/verification.json)","","入口索引不复制客户端、安装包、用户数据或整份源码。")|Set-Content -LiteralPath (Join-Path $destination 'README.md') -Encoding utf8
 $report;return
}
