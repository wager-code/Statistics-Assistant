param([string]$ApplicationDirectory,[string]$SetupDirectory,[string]$MsixDirectory,[string]$VerificationDirectory,[string]$OutputDirectory='deliverables/current')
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
$setup=Get-Content -LiteralPath (Join-Path $deliverySetup 'build-report.json') -Raw|ConvertFrom-Json
$msix=Get-Content -LiteralPath (Join-Path $deliveryMsix 'build-report.json') -Raw|ConvertFrom-Json
$ui=Get-Content -LiteralPath (Join-Path $deliveryVerification 'verification.json') -Raw|ConvertFrom-Json
$flow=Get-Content -LiteralPath (Join-Path $deliveryVerification 'native-workflow/ui-workflow-smoke.json') -Raw|ConvertFrom-Json
if(-not $setup.Success -or -not $msix.Success -or -not $ui.Success -or -not $flow.MidFlowOverviewUpdated -or $flow.LiveReceiverEnabled){throw 'Required packaging or synthetic UI acceptance missing.'}
$version=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $deliveryApp 'MessageAssistant.dll')).FileVersion)
if($version -ge [version]'0.10.0.0' -and -not($ui.Cases|Where-Object {$_.Test -eq 'UI-audit-workflow'-and $_.Success})){throw 'Audit acceptance missing.'}
if(-not $setup.EmbeddedVerification.Success -or -not $setup.EmbeddedVerification.EmbeddedPayloadVerified -or -not $setup.EmbeddedVerification.ExtractedFilesRemoved){throw 'Rebuild installer with actual embedded-payload verification first.'}
if(-not([IO.Path]::GetFullPath($setup.Installer).StartsWith($deliverySetup+'\',[StringComparison]::OrdinalIgnoreCase))-or -not([IO.Path]::GetFullPath($msix.Package).StartsWith($deliveryMsix+'\',[StringComparison]::OrdinalIgnoreCase))){throw 'Package report points outside its build output.'}
if((Get-FileHash -LiteralPath $setup.Installer).Hash-ne $setup.Sha256 -or (Get-FileHash -LiteralPath $msix.Package).Hash-ne $msix.Sha256){throw 'Final package changed after verification.'}
if($setup.AppHashes.Exe-ne (Get-FileHash -LiteralPath (Join-Path $deliveryApp 'MessageAssistant.exe')).Hash -or $setup.AppHashes.Dll-ne (Get-FileHash -LiteralPath (Join-Path $deliveryApp 'MessageAssistant.dll')).Hash){throw 'Installer does not match this client.'}
if($msix.AppHashes.Exe-ne $setup.AppHashes.Exe -or $msix.AppHashes.Dll-ne $setup.AppHashes.Dll){throw 'MSIX and installer do not match the same client.'}
$report=[pscustomobject]@{Version=$version.ToString(3);IndexOnly=$true;Application=$deliveryApp;Installer=$setup.Installer;InstallerSha256=$setup.Sha256;Msix=$msix.Package;MsixSha256=$msix.Sha256;Verification=$deliveryVerification;UiFlowsPassed=@($ui.Cases|Where-Object {$_.Test -like 'UI-*'-and $_.Success}).Count;EmbeddedPayloadVerified=$true;Signed=$false;Installed=$false;NewBuildRealWeChatReceptionVerified=$false}
[void](New-Item -ItemType Directory -Path $destination -Force)
[IO.File]::WriteAllText($owner,'MessageAssistant delivery index')
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $destination 'delivery-report.json') -Encoding utf8
$index=@"
# 当前构建入口

此目录只保存入口和校验报告，不复制客户端、安装包或整份源码。重复运行更新同一目录。

- 客户端：[$deliveryApp]($deliveryApp)
- 安装器：[$($setup.Installer)]($($setup.Installer))
- 未签名 MSIX：[$($msix.Package)]($($msix.Package))
- 源码与使用说明：[$BuildStorageRoot/README.md]($BuildStorageRoot/README.md)
- 自动验证：[$deliveryVerification/verification.json]($deliveryVerification/verification.json)

自动验证使用合成消息；真实微信兼容性和安装验收以使用说明中的未验证项目为准。
"@
$index|Set-Content -LiteralPath (Join-Path $destination 'README.md') -Encoding utf8
$report
