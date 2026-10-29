param([Parameter(Mandatory)][string]$ApplicationDirectory)
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
$setupRoot=Split-Path -Parent $PSScriptRoot;$setupApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $setupApp.StartsWith($setupRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-or -not(Test-Path -LiteralPath (Join-Path $setupApp 'MessageAssistant.exe'))){throw 'Use an isolated complete application build under artifacts.'}
$setupVersion=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $setupApp 'MessageAssistant.dll')).FileVersion)
$setupLabel=('{0}.{1}' -f $setupVersion.Major,$setupVersion.Minor);$setupRelease=$setupVersion.ToString(3)
$setupOutput=Join-Path $setupRoot ('artifacts/setup-v'+$setupLabel+'-'+[Guid]::NewGuid().ToString('N'));[void](New-Item -ItemType Directory -Path $setupOutput)
$setupUninstall=Join-Path $setupOutput 'uninstaller'
Push-Location $setupRoot
try{
 foreach($setupDoc in @("ASSISTANT-V$setupLabel.md","ASSISTANT-V$setupLabel-VALIDATION.md","USER-ACCEPTANCE-V$setupLabel.md")){if(-not(Test-Path -LiteralPath (Join-Path $setupRoot ('docs/'+$setupDoc)))){throw ('Missing delivery documentation: '+$setupDoc)};Copy-Item -LiteralPath (Join-Path $setupRoot ('docs/'+$setupDoc)) -Destination (Join-Path $setupApp $setupDoc)}
 Copy-Item -LiteralPath (Join-Path $setupRoot "docs/ASSISTANT-V$setupLabel.md") -Destination (Join-Path $setupApp 'README.md')
 [void](New-Item -ItemType Directory -Path (Join-Path $setupApp 'samples/import') -Force)
 foreach($setupSample in Get-ChildItem -LiteralPath (Join-Path $setupRoot 'samples/import') -File){Copy-Item -LiteralPath $setupSample.FullName -Destination (Join-Path $setupApp ('samples/import/'+$setupSample.Name))}
 & dotnet publish src/MessageAssistant.Setup -c Release -r win-x64 -p:AssemblyName=MessageAssistant.Uninstall "-p:Version=$setupRelease" -p:RestorePackagesPath="$setupRoot\packages" -o $setupUninstall
 if($LASTEXITCODE -ne 0){throw 'Uninstaller build failed.'}
 Copy-Item -LiteralPath (Join-Path $setupUninstall 'MessageAssistant.Uninstall.exe') -Destination (Join-Path $setupApp 'MessageAssistant.Uninstall.exe')
 $setupFiles=[ordered]@{};$setupSources=[Collections.Generic.List[object]]::new()
 foreach($setupFile in Get-ChildItem -LiteralPath $setupApp -Recurse -File){
  $setupRelative=$setupFile.FullName.Substring($setupApp.Length+1).Replace('\','/')
  if($setupRelative -match '(^|/)(data|logs|test-data)(/|$)' -or $setupRelative -match '\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$|\.pdb$' -or $setupRelative -eq 'release-manifest.json'){continue}
  if($setupFile.Extension -eq '.json' -and $setupFile.Name -notmatch '\.(deps|runtimeconfig)\.json$' -and $setupRelative -notmatch '^samples/import/[^/]+\.json$'){continue}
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
 [pscustomobject]@{Success=$true;Installer=$setupExe;Payload=$setupPayload;Sha256=(Get-FileHash -LiteralPath $setupExe).Hash;Files=$setupFiles.Count;Signed=$false;Installed=$false;UserDataIncluded=$false}|ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $setupOutput 'build-report.json') -Encoding utf8
 Get-Content -LiteralPath (Join-Path $setupOutput 'build-report.json')
}finally{Pop-Location}
