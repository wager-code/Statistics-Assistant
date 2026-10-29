param([string]$NativeDirectory='artifacts\NativeGroupReceiver-v06')
$ErrorActionPreference='Stop'
$researchRoot=Split-Path -Parent $PSScriptRoot
Push-Location $researchRoot
try {
 $native=[IO.Path]::GetFullPath((Join-Path $researchRoot $NativeDirectory))
 if(-not $native.StartsWith(($researchRoot+'\artifacts\'),[StringComparison]::OrdinalIgnoreCase)){throw 'Native directory outside artifacts.'}
 & pwsh -NoProfile -File scripts/Build-NativeGroupReceiver.ps1 -OutputDirectory $NativeDirectory
 if($LASTEXITCODE -ne 0){throw 'Native build failed.'}
 & dotnet publish src/NativeTargetPreview -c Release -p:RestorePackagesPath="$researchRoot\packages" -o artifacts/NativeTargetPreview
 if($LASTEXITCODE -ne 0){throw 'Preview host publish failed.'}
 Copy-Item -LiteralPath (Join-Path $native 'NativeGroupReceiver.dll') -Destination artifacts/NativeTargetPreview/NativeGroupReceiver.dll
 & artifacts/NativeTargetPreview/NativeTargetPreview.exe --self-check
 if($LASTEXITCODE -ne 0){throw 'Preview own-process self-check failed.'}
 $hash=(Get-FileHash artifacts/NativeTargetPreview/NativeTargetPreview.exe -Algorithm SHA256).Hash
 [IO.File]::WriteAllText((Join-Path $researchRoot 'src\MessageAssistant.Receiving\PreviewHostManifest.g.cs'),"namespace MessageAssistant.Receiving;`npublic static class PreviewHostManifest { public const string ExeSha256=`"$hash`"; }`n",[Text.UTF8Encoding]::new($false))
} finally {Pop-Location}
