param([string]$Name = 'MessageAssistant-source.zip')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$projectPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([IO.Path]::GetFileName($Name) -ne $Name -or -not $Name.EndsWith('.zip')) { throw 'Name must be a .zip filename without directories.' }
$zipPath = Join-Path $projectPath ('artifacts\' + $Name)
if (Test-Path -LiteralPath $zipPath) { throw 'Archive exists; choose another name.' }
$rootFiles = @('.gitignore','AGENTS.md','Directory.Build.props','global.json','NuGet.Config','README.md','WeChatNotificationAssistant.sln','design-qa.md')
$files = @($rootFiles | ForEach-Object { Get-Item -LiteralPath (Join-Path $projectPath $_) })
foreach ($folder in @('src','tests','scripts','docs','third_party','samples')) { $files += @(Get-ChildItem -LiteralPath (Join-Path $projectPath $folder) -Recurse -File) }
$zip = [IO.Compression.ZipFile]::Open($zipPath,[IO.Compression.ZipArchiveMode]::Create)
try {
 foreach ($file in $files) {
  $relative = $file.FullName.Substring($projectPath.Length+1)
  if ($relative -match '(^|\\)(bin|obj|packages|data|test-data|artifacts|deliverables|local-only|\.git|__pycache__)(\\|$)' -or $file.Name -match '\.db(?:-wal|-shm|-journal)?$|\.(bak|log|pfx|p12|pem|key|cer|pyc|exe|dll|obj|pdb|lib|exp|zip|7z|msix|msixbundle)$') { continue }
  [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$relative.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal) | Out-Null
 }
} finally { $zip.Dispose() }
Get-Item -LiteralPath $zipPath | Select-Object FullName,Length
