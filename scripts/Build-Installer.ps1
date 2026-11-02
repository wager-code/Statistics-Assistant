param([Parameter(Mandatory)][string]$ApplicationDirectory,[string]$OutputDirectory,[switch]$KeepIntermediates)
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
$setupRoot=Split-Path -Parent $PSScriptRoot;$setupApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $setupApp.StartsWith($setupRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-or -not(Test-Path -LiteralPath (Join-Path $setupApp 'MessageAssistant.exe'))){throw 'Use an isolated complete application build under artifacts.'}
$setupVersion=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $setupApp 'MessageAssistant.dll')).FileVersion)
$setupLabel=('{0}.{1}' -f $setupVersion.Major,$setupVersion.Minor);$setupRelease=$setupVersion.ToString(3)
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$setupOutput=Resolve-BuildOutput -Role Installer -Override $OutputDirectory
if($setupOutput.Equals($setupApp,[StringComparison]::OrdinalIgnoreCase)-or $setupApp.StartsWith($setupOutput+'\',[StringComparison]::OrdinalIgnoreCase)-or $setupOutput.StartsWith($setupApp+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Package output and application must be separate.'}
& (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $setupApp
& (Join-Path $PSScriptRoot 'Reset-OwnedPackageOutput.ps1') -Directory $setupOutput | Out-Null
$setupUninstall=Join-Path $setupOutput 'uninstaller'
Register-ProjectBuildCaches @('src/MessageAssistant.Setup')
Push-Location $setupRoot
try{
 & (Join-Path $PSScriptRoot 'Copy-DeliveryDocumentation.ps1') -ApplicationDirectory $setupApp
 & dotnet publish src/MessageAssistant.Setup -c Release -r win-x64 -p:AssemblyName=MessageAssistant.Uninstall "-p:Version=$setupRelease" -p:RestorePackagesPath="$setupRoot\packages" -o $setupUninstall
 if($LASTEXITCODE -ne 0){throw 'Uninstaller build failed.'}
 Copy-Item -LiteralPath (Join-Path $setupUninstall 'MessageAssistant.Uninstall.exe') -Destination (Join-Path $setupApp 'MessageAssistant.Uninstall.exe')
 $setupFiles=[ordered]@{};$setupSources=[Collections.Generic.List[object]]::new()
 foreach($setupFile in Get-ChildItem -LiteralPath $setupApp -Recurse -File){
  $setupRelative=$setupFile.FullName.Substring($setupApp.Length+1).Replace('\','/')
  if($setupRelative -match '(^|/)(data|logs|test-data)(/|$)' -or $setupRelative -match '\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$|\.pdb$' -or $setupRelative -eq 'release-manifest.json'){continue}
  if($setupFile.Extension -eq '.json' -and $setupFile.Name -notmatch '\.(deps|runtimeconfig)\.json$' -and $setupRelative -notmatch '^samples/import/[^/]+\.json$'){continue}
  if($setupFile.Extension -eq '.md' -and $setupRelative -notmatch '/' -and $setupRelative -notin @('README.md','design-qa.md')){continue}
  $setupFiles[$setupRelative]=(Get-FileHash -LiteralPath $setupFile.FullName -Algorithm SHA256).Hash;$setupSources.Add([pscustomobject]@{File=$setupFile.FullName;Relative=$setupRelative})
 }
 $setupManifest=[pscustomobject]@{Product='WeChatMessageAssistant';Version=$setupRelease;Files=$setupFiles}|ConvertTo-Json -Depth 5
 $setupPayload=Join-Path $setupOutput 'payload.zip';$setupZip=[IO.Compression.ZipFile]::Open($setupPayload,[IO.Compression.ZipArchiveMode]::Create)
 try{
  foreach($setupSource in $setupSources){[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($setupZip,$setupSource.File,$setupSource.Relative,[IO.Compression.CompressionLevel]::Optimal)|Out-Null}
  $setupEntry=$setupZip.CreateEntry('release-manifest.json');$setupWriter=[IO.StreamWriter]::new($setupEntry.Open(),[Text.UTF8Encoding]::new($false));try{$setupWriter.Write($setupManifest)}finally{$setupWriter.Dispose()}
 }finally{$setupZip.Dispose()}
 & dotnet publish src/MessageAssistant.Setup -c Release -r win-x64 -p:AssemblyName=MessageAssistant.Setup "-p:Version=$setupRelease" "-p:SetupPayload=$setupPayload" -p:RestorePackagesPath="$setupRoot\packages" -o (Join-Path $setupOutput 'installer')
 if($LASTEXITCODE -ne 0){throw 'Installer build failed.'}
 $setupExe=Join-Path $setupOutput 'installer/MessageAssistant.Setup.exe'
 [pscustomobject]@{Success=$false;Installer=$setupExe;Payload=$setupPayload;Sha256=(Get-FileHash -LiteralPath $setupExe).Hash;Files=$setupFiles.Count;Signed=$false;Installed=$false;UserDataIncluded=$false}|ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $setupOutput 'build-report.json') -Encoding utf8
 $setupSelfTest=Join-Path $setupOutput 'self-test'
 $setupStart=[Diagnostics.ProcessStartInfo]::new($setupExe);$setupStart.UseShellExecute=$false;$setupStart.CreateNoWindow=$true;$setupStart.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden;$setupStart.ArgumentList.Add('--verify-embedded-payload');$setupStart.ArgumentList.Add($setupSelfTest)
 $setupProcess=[Diagnostics.Process]::Start($setupStart);try{if(-not $setupProcess.WaitForExit(55000)){$setupProcess.Kill();throw 'Embedded payload self-test timed out; intermediates retained.'};if($setupProcess.ExitCode -ne 0){throw 'Embedded payload self-test failed; intermediates retained.'}}finally{$setupProcess.Dispose()}
 $setupEmbedded=Get-Content -LiteralPath (Join-Path $setupSelfTest 'embedded-verification.json') -Raw|ConvertFrom-Json
 if(-not $setupEmbedded.Success -or $setupEmbedded.PayloadSha256 -ne (Get-FileHash -LiteralPath $setupPayload).Hash){throw 'Actual embedded payload mismatch; intermediates retained.'}
 Copy-Item -LiteralPath (Join-Path $setupSelfTest 'embedded-verification.json') -Destination (Join-Path $setupOutput 'embedded-verification.json')
 $setupReport=Get-Content -LiteralPath (Join-Path $setupOutput 'build-report.json') -Raw|ConvertFrom-Json
 $setupReport.Success=$true
 $setupReport|Add-Member -NotePropertyName EmbeddedVerification -NotePropertyValue $setupEmbedded -Force
 $setupReport|Add-Member -NotePropertyName AppHashes -NotePropertyValue ([pscustomobject]@{Exe=(Get-FileHash -LiteralPath (Join-Path $setupApp 'MessageAssistant.exe')).Hash;Dll=(Get-FileHash -LiteralPath (Join-Path $setupApp 'MessageAssistant.dll')).Hash}) -Force
 foreach($component in @('Core','Storage','Receiving')){$setupReport.AppHashes|Add-Member -NotePropertyName $component -NotePropertyValue (Get-FileHash -LiteralPath (Join-Path $setupApp ('MessageAssistant.'+$component+'.dll'))).Hash -Force}
 $setupReport|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $setupOutput 'build-report.json') -Encoding utf8
 $setupCompleted=Complete-PackageStorage -Kind Installer -Directory $setupOutput -KeepIntermediates:$KeepIntermediates
 if(-not $KeepIntermediates){$setupCacheRemoved=Clear-ProjectBuildCaches @('src/MessageAssistant.Setup') -IncludeObjects}
 $setupCompleted|ConvertTo-Json -Depth 8
}finally{Pop-Location}
