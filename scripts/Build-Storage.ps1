# Shared output lifecycle. This never scans for arbitrary old versions or data.
$BuildStorageRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
function Assert-BuildStoragePath([string]$Path){
 $full=if([IO.Path]::IsPathRooted($Path)){[IO.Path]::GetFullPath($Path)}else{[IO.Path]::GetFullPath((Join-Path $BuildStorageRoot $Path))}
 $full=$full.TrimEnd('\','/')
 if(-not $full.StartsWith($BuildStorageRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Build output must be a child of project artifacts.'}
 for($part=$full;$part -and $part.StartsWith($BuildStorageRoot,[StringComparison]::OrdinalIgnoreCase);$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and ((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse point in build output path.'}}
 return $full
}
function Resolve-BuildOutput([ValidateSet('Native','Client','Installer','Msix','Verification')][string]$Role,[string]$Override){
 $defaults=@{Native='artifacts/source-build-current';Client='artifacts/MessageAssistant-current';Installer='artifacts/installer-current';Msix='artifacts/msix-current';Verification='artifacts/verification-current'}
 if($Override){return Assert-BuildStoragePath $Override}
 $settings=Join-Path $BuildStorageRoot 'local-only/build-locations.json'
 if(Test-Path -LiteralPath $settings){$locations=Get-Content -LiteralPath $settings -Raw|ConvertFrom-Json;if($locations.$Role){return Assert-BuildStoragePath ([string]$locations.$Role)}}
 return Assert-BuildStoragePath $defaults[$Role]
}
function Assert-SeparateBuildOutputs([string[]]$Paths){
 $resolved=@($Paths|ForEach-Object {Assert-BuildStoragePath $_})
 for($i=0;$i -lt $resolved.Count;$i++){for($j=$i+1;$j -lt $resolved.Count;$j++){if($resolved[$i].Equals($resolved[$j],[StringComparison]::OrdinalIgnoreCase)-or $resolved[$i].StartsWith($resolved[$j]+'\',[StringComparison]::OrdinalIgnoreCase)-or $resolved[$j].StartsWith($resolved[$i]+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Build output roles must be separate directories.'}}}
}
function Remove-GeneratedChildren([string]$Parent,[string[]]$Names,[string]$OwnerName,[string]$OwnerValue,[switch]$ProjectCache){
 $parentFull=[IO.Path]::GetFullPath($Parent)
 if($ProjectCache){$relative=[IO.Path]::GetRelativePath($BuildStorageRoot,$parentFull);if($relative -notmatch '^(src|tests)\\[^\\]+\\(bin|obj)$'){throw 'Only direct project bin/obj caches may be cleaned.'}}
 else{$parentFull=Assert-BuildStoragePath $parentFull}
 if([IO.Path]::GetFileName($OwnerName)-ne $OwnerName -or [string]::IsNullOrWhiteSpace($OwnerName)){throw 'Owner marker must be an immediate filename.'}
 for($part=$parentFull;$part -and $part.StartsWith($BuildStorageRoot,[StringComparison]::OrdinalIgnoreCase);$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part)-and ((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Cleanup parent cannot contain links.'}}
 $owner=Join-Path $parentFull $OwnerName
 if(-not (Test-Path -LiteralPath $owner)-or [IO.File]::ReadAllText($owner)-ne $OwnerValue){throw 'Generated output ownership missing; cleanup refused.'}
 $targets=@();$total=0L
 foreach($name in $Names){
  if([string]::IsNullOrWhiteSpace($name)-or [IO.Path]::GetFileName($name)-ne $name-or $name -in @('.','..',$OwnerName)){throw 'Cleanup accepts immediate generated children only.'}
  $target=[IO.Path]::GetFullPath((Join-Path $parentFull $name));if([IO.Path]::GetDirectoryName($target)-ne $parentFull){throw 'Cleanup target escapes its owner.'}
  if(-not(Test-Path -LiteralPath $target)){continue}
  $items=@(Get-Item -LiteralPath $target)+@(Get-ChildItem -LiteralPath $target -Recurse -Force)
  if(@($items|Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint)-ne 0}).Count){throw 'Reparse point in generated output; cleanup refused.'}
  if(@($items|Where-Object {$_.Name -eq 'data'-or $_.Name -match '\.(db|sqlite|sqlite3)(-wal|-shm|-journal)?$|\.bak$|\.pfx$|\.p12$|\.pem$|\.key$'-or $_.Name -in @('settings.json','config.json')}).Count){throw 'Potential user data in generated output; cleanup refused.'}
  $total+=($items|Where-Object {-not $_.PSIsContainer}|Sort-Object FullName -Unique|Measure-Object Length -Sum).Sum
  $targets+=$target
 }
 # Guard the whole owner before the first removal, including all other processes.
 & (Join-Path $BuildStorageRoot 'scripts/Assert-BuildOutputIdle.ps1') -Directory $parentFull -AllowProjectCache:$ProjectCache | Out-Null
 foreach($target in $targets){
  if(-not $target.StartsWith($parentFull+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe final cleanup path.'}
  Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction Stop
 }
 return $total
}
function Register-ProjectBuildCaches([string[]]$Projects){
 foreach($project in $Projects){
  if($project -notmatch '^(src|tests)/[A-Za-z0-9.]+$'-or -not(Test-Path -LiteralPath (Join-Path $BuildStorageRoot ($project+'/'+[IO.Path]::GetFileName($project)+'.csproj')))){throw 'Unknown project cache owner.'}
  foreach($name in @('bin','obj')){
   $folder=Join-Path $BuildStorageRoot ($project+'/'+$name)
   # Existing unmarked folders may belong to an IDE/user; never adopt them silently.
   if(-not(Test-Path -LiteralPath $folder)){
    for($part=[IO.Path]::GetDirectoryName($folder);$part -and $part.StartsWith($BuildStorageRoot,[StringComparison]::OrdinalIgnoreCase);$part=[IO.Path]::GetDirectoryName($part)){if((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Project cache parent is a link.'}}
    [void](New-Item -ItemType Directory -Path $folder)
    [IO.File]::WriteAllText((Join-Path $folder '.build-cache-owner'),'MessageAssistant generated cache: '+$project+'/'+$name)
   }
  }
 }
}
function Clear-ProjectBuildCaches([string[]]$Projects,[switch]$IncludeObjects){
 $removed=0L
 foreach($project in $Projects){
 if($project -notmatch '^(src|tests)/[A-Za-z0-9.]+$'-or -not(Test-Path -LiteralPath (Join-Path $BuildStorageRoot ($project+'/'+[IO.Path]::GetFileName($project)+'.csproj')))){throw 'Unknown project cache owner.'}
 foreach($name in $(if($IncludeObjects){@('bin','obj')}else{@('bin')})){
  $folder=Join-Path $BuildStorageRoot ($project+'/'+$name);$owner=Join-Path $folder '.build-cache-owner'
  if(-not(Test-Path -LiteralPath $owner)){continue}
  try{$children=@(Get-ChildItem -LiteralPath $folder -Force|Where-Object {$_.Name -ne '.build-cache-owner'}|ForEach-Object {$_.Name});$removed+=Remove-GeneratedChildren -Parent $folder -Names $children -OwnerName '.build-cache-owner' -OwnerValue ('MessageAssistant generated cache: '+$project+'/'+$name) -ProjectCache}
  catch{Write-Warning ('Cache retained for safety: '+$project+'/'+$name+'; '+$_.Exception.Message)}
 }}
 return $removed
}
function Complete-PackageStorage([ValidateSet('Installer','Msix')][string]$Kind,[string]$Directory,[switch]$KeepIntermediates){
 $folder=Assert-BuildStoragePath $Directory;$reportFile=Join-Path $folder 'build-report.json';$report=Get-Content -LiteralPath $reportFile -Raw|ConvertFrom-Json
 $product=if($Kind -eq 'Installer'){$report.Installer}else{$report.Package}
 if(-not $report.Success -or -not $product -or -not ([IO.Path]::GetFullPath($product).StartsWith($folder+'\',[StringComparison]::OrdinalIgnoreCase))-or (Get-FileHash -LiteralPath $product).Hash-ne $report.Sha256){throw 'Final package verification failed; intermediates retained.'}
 $report|Add-Member -NotePropertyName IntermediatesKept -NotePropertyValue ([bool]$KeepIntermediates) -Force
 if(-not $KeepIntermediates){$names=if($Kind -eq 'Installer'){@('payload.zip','uninstaller','self-test')}else{@('package')};$bytes=Remove-GeneratedChildren -Parent $folder -Names $names -OwnerName '.package-output-owner' -OwnerValue 'MessageAssistant package build';$report|Add-Member -NotePropertyName IntermediateBytesRemoved -NotePropertyValue $bytes -Force;if($Kind -eq 'Installer'){$report.Payload=$null}}
 $report|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $reportFile -Encoding utf8
 return $report
}
