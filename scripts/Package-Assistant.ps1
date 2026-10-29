param([string]$Name='MessageAssistant-v0.9.zip',[Parameter(Mandatory)][string]$ApplicationDirectory)
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
$packageRoot=Split-Path -Parent $PSScriptRoot;$packageApp=[IO.Path]::GetFullPath($ApplicationDirectory)
if(-not $packageApp.StartsWith($packageRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)-or -not(Test-Path -LiteralPath (Join-Path $packageApp 'MessageAssistant.exe'))){throw 'Use a complete isolated application build under artifacts.'}
if([IO.Path]::GetFileName($Name)-ne $Name-or -not $Name.EndsWith('.zip')){throw 'Name must be one zip filename.'}
$packageZip=Join-Path $packageRoot ('artifacts/'+$Name);if(Test-Path -LiteralPath $packageZip){throw 'Archive exists; choose another name.'}
$archive=[IO.Compression.ZipFile]::Open($packageZip,[IO.Compression.ZipArchiveMode]::Create)
try{
 foreach($file in Get-ChildItem -LiteralPath $packageApp -File -Recurse){
  $relative=$file.FullName.Substring($packageApp.Length+1).Replace('\','/')
  if($relative -match '(^|/)(data|logs|test-data)(/|$)|\.db(?:-wal|-shm|-journal)?$|\.bak$|\.log$|\.pfx$|\.p12$'){continue}
  if($file.Extension-eq '.json'-and $file.Name-notmatch '\.(deps|runtimeconfig)\.json$'-and $relative-notmatch '^samples/import/[^/]+\.json$'){continue}
  [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$relative,[IO.Compression.CompressionLevel]::Optimal)|Out-Null
 }
}finally{$archive.Dispose()}
Get-Item -LiteralPath $packageZip|Select-Object FullName,Length
