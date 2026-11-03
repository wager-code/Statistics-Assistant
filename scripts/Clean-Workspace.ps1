param([switch]$Apply)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Build-Storage.ps1')
$cleanupRoot=[IO.Path]::GetFullPath($BuildStorageRoot)
$activeClient=Resolve-BuildOutput Client
$activeNative=Resolve-BuildOutput Native
$activeVerification=Resolve-BuildOutput Verification
$candidates=[Collections.Generic.List[string]]::new()
$clientHash=(Get-FileHash -LiteralPath (Join-Path $activeClient 'MessageAssistant.dll')).Hash
foreach($folder in Get-ChildItem -LiteralPath (Join-Path $cleanupRoot 'artifacts') -Directory){
 if($folder.FullName-in @($activeClient,$activeNative,$activeVerification)){continue}
 if($folder.Name-like 'MessageAssistant-v*'){$candidates.Add($folder.FullName);continue}
 if($folder.Name-like 'setup-v*'-or $folder.Name-like 'msix-v*'){
  $reportPath=Join-Path $folder.FullName 'build-report.json'
  if(Test-Path -LiteralPath $reportPath){$package=Get-Content -LiteralPath $reportPath -Raw|ConvertFrom-Json;if($package.Success-and $package.AppHashes.Dll-ne $clientHash){$candidates.Add($folder.FullName)}}
 }
}
foreach($relative in @('artifacts/client-reference','artifacts/tooling','local-only/node_modules','local-only/source-upload')){if(Test-Path -LiteralPath (Join-Path $cleanupRoot $relative)){$candidates.Add((Join-Path $cleanupRoot $relative))}}
foreach($archive in Get-ChildItem -LiteralPath (Join-Path $cleanupRoot 'artifacts') -File -Filter '*source*.zip'){$candidates.Add($archive.FullName)}
$deleted=[Collections.Generic.List[object]]::new();$skipped=[Collections.Generic.List[object]]::new();$planned=[Collections.Generic.List[object]]::new()
foreach($candidate in $candidates){
 try{
  $full=[IO.Path]::GetFullPath($candidate)
  if(-not $full.StartsWith($cleanupRoot+'\',[StringComparison]::OrdinalIgnoreCase)-or $full-in @($activeClient,$activeNative,$activeVerification)){throw 'Protected or out-of-workspace target'}
  for($parent=$full;$parent-and $parent.StartsWith($cleanupRoot,[StringComparison]::OrdinalIgnoreCase);$parent=[IO.Path]::GetDirectoryName($parent)){if((Get-Item -LiteralPath $parent).Attributes-band [IO.FileAttributes]::ReparsePoint){throw 'Linked ancestry'}}
  $item=Get-Item -LiteralPath $full;$items=@($item)+@(if($item.PSIsContainer){Get-ChildItem -LiteralPath $full -Recurse -Force})
  if(@($items|Where-Object {$_.Attributes-band [IO.FileAttributes]::ReparsePoint}).Count){throw 'Linked content'}
  if(@($items|Where-Object {$_.Name-match '\.(db|sqlite|sqlite3)(-wal|-shm|-journal)?$|\.(bak|xlsx|csv|pfx|p12|pem|key)$'-or $_.Name-in @('data','manual-entry','settings.json','config.json')}).Count){throw 'Contains possible user data; retained'}
  $entry=[pscustomobject]@{Path=$full;Bytes=[long](($items|Where-Object {-not $_.PSIsContainer}|Measure-Object Length -Sum).Sum)};$planned.Add($entry)
  if(-not $Apply){continue}
  # Load the shared Restart Manager check before local-only dependency cleanup.
  & (Join-Path $PSScriptRoot 'Assert-BuildOutputIdle.ps1') -Directory $activeVerification | Out-Null
  $resources=@($items|Where-Object {-not $_.PSIsContainer-and $_.Extension-in @('.exe','.dll','.pdb','.pri','.node') }|ForEach-Object {$_.FullName})
  if($resources.Count){[OwnedBuildResourceGuard]::Check([string[]]$resources)}
  if(-not $full.StartsWith($cleanupRoot+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe final target'}
  Remove-Item -LiteralPath $full -Recurse -Force
  $deleted.Add($entry)
 }catch{$skipped.Add([pscustomobject]@{Path=$candidate;Reason=$_.Exception.Message})}
}
$cacheBytes=0L
if($Apply){$projects=@(Get-ChildItem (Join-Path $cleanupRoot 'src/*/*.csproj'),(Join-Path $cleanupRoot 'tests/*/*.csproj') -File|ForEach-Object {[IO.Path]::GetRelativePath($cleanupRoot,$_.DirectoryName).Replace('\','/')});$cacheBytes=Clear-ProjectBuildCaches -Projects $projects}
$result=[pscustomobject]@{Applied=[bool]$Apply;Planned=$planned;Deleted=$deleted;Skipped=$skipped;DeletedBytes=[long](($deleted|Measure-Object Bytes -Sum).Sum)+$cacheBytes;CacheBytes=$cacheBytes;CurrentClient=$activeClient;UserDataDeleted=$false;PackagesCacheDeleted=$false}
$result|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $cleanupRoot 'local-only/cleanup-current.json') -Encoding utf8
[pscustomobject]@{Applied=$result.Applied;PlannedTargets=$planned.Count;DeletedTargets=$deleted.Count;Skipped=$skipped;PlannedMiB=[math]::Round((($planned|Measure-Object Bytes -Sum).Sum)/1MB,1);FreedMiB=[math]::Round($result.DeletedBytes/1MB,1)}|ConvertTo-Json -Depth 4
